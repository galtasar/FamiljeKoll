"""Starts FamiljeKoll on a Google Nest Hub.

Runs on a Raspberry Pi on the same network as the Hub:
- Voice trigger: a Google Home routine sets the Hub's volume to an odd value (default 7 %). When the Pi sees it,
  it restores the previous volume and casts FamiljeKoll.
- Schedule (optional): inside the time window, FamiljeKoll is cast whenever the Hub has been idle for a while,
  and it is stopped when the window ends.

Configuration comes from environment variables (see familjekoll-cast.env.example).
"""

from __future__ import annotations

import json
import logging
import os
import threading
import time
import urllib.request
from dataclasses import dataclass
from datetime import datetime
from datetime import time as dtime

NAMESPACE = "urn:x-cast:se.familjekoll"
log = logging.getLogger("familjekoll-cast")


# --- Pure helpers (unit tested) ---------------------------------------------------------------------------------

def parse_window(text: str | None) -> tuple[dtime, dtime] | None:
    """'06:30-21:00' -> (06:30, 21:00). Empty -> None (no schedule). Windows may pass midnight ('22:00-02:00')."""
    if not text or not text.strip():
        return None
    start, end = (dtime.fromisoformat(part.strip()) for part in text.split("-", 1))
    if start == end:
        raise ValueError("FK_SCHEDULE start and end must differ")
    return start, end


def in_window(now: dtime, window: tuple[dtime, dtime] | None) -> bool:
    if window is None:
        return False
    start, end = window
    return start <= now < end if start < end else now >= start or now < end


def is_trigger(volume: float | None, trigger: float, tolerance: float = 0.004) -> bool:
    return volume is not None and abs(volume - trigger) < tolerance


@dataclass(frozen=True)
class Config:
    url: str
    device_key: str
    app_id: str = "2F006512"
    hub_name: str = "Hall"
    trigger_volume: float = 0.07
    schedule: tuple[dtime, dtime] | None = None
    idle_minutes: float = 5
    keepalive: tuple[dtime, dtime] | None = None

    @staticmethod
    def from_env(env: dict[str, str]) -> Config:
        missing = [k for k in ("FK_URL", "FK_DEVICE_KEY") if not env.get(k)]
        if missing:
            raise SystemExit(f"Saknar inställning: {', '.join(missing)} (se /etc/familjekoll-cast.env)")
        return Config(
            url=env["FK_URL"].rstrip("/"),
            device_key=env["FK_DEVICE_KEY"],
            app_id=env.get("FK_APP_ID") or "2F006512",
            hub_name=env.get("FK_HUB_NAME") or "Hall",
            trigger_volume=float(env.get("FK_TRIGGER_VOLUME") or 0.07),
            schedule=parse_window(env.get("FK_SCHEDULE")),
            idle_minutes=float(env.get("FK_IDLE_MINUTES") or 5),
            keepalive=parse_window(env.get("FK_KEEPALIVE")),
        )


# --- Server ------------------------------------------------------------------------------------------------------

def fetch_token(cfg: Config) -> str:
    """Exchanges the device key for a short-lived cast token (only allows the week view + marking done)."""
    req = urllib.request.Request(
        f"{cfg.url}/api/cast/device-token", method="POST", data=b"",
        headers={"X-Device-Key": cfg.device_key, "User-Agent": "familjekoll-cast"},
    )
    with urllib.request.urlopen(req, timeout=20) as res:
        return json.load(res)["token"]


KEEPALIVE_EVERY_S = 10 * 60


def ping(cfg: Config) -> None:
    """Light anonymous request that keeps the App Service (free plan) from going to sleep."""
    req = urllib.request.Request(f"{cfg.url}/api/public-config", headers={"User-Agent": "familjekoll-cast"})
    with urllib.request.urlopen(req, timeout=60) as res:
        res.read()


# --- Cast --------------------------------------------------------------------------------------------------------

class Runner:
    """Status callbacks arrive on pychromecast's socket thread; all slow work happens in run() on the main thread."""

    def __init__(self, cfg: Config, cast) -> None:
        from pychromecast.controllers import BaseController

        class FamiljeKollController(BaseController):
            def receive_message(self, _message, _data) -> bool:
                return True

        self.cfg = cfg
        self.cast = cast
        self.controller = FamiljeKollController(NAMESPACE, supporting_app_id=cfg.app_id)
        cast.register_handler(self.controller)
        cast.register_status_listener(self)
        self.wake = threading.Event()
        self.lock = threading.Lock()
        self.last_volume: float | None = None  # last volume that was not the trigger
        self.prev_volume: float | None = None  # last volume seen at all; None until the first status (= baseline)
        self.restore_volume: float | None = None
        self.triggered = False
        self.idle_since: float | None = None

    def new_cast_status(self, status) -> None:
        with self.lock:
            volume = status.volume_level
            # Fire only when the volume changes *to* the trigger value. The first status after connecting is just the
            # starting point (the Hub may already be at the trigger volume), and staying there does not fire again.
            if (self.prev_volume is not None and is_trigger(volume, self.cfg.trigger_volume)
                    and not is_trigger(self.prev_volume, self.cfg.trigger_volume)):
                log.info("Röst-trigger (volym %.2f)", volume)
                self.triggered = True
                self.restore_volume = self.last_volume
                self.wake.set()
            elif volume is not None and not is_trigger(volume, self.cfg.trigger_volume):
                self.last_volume = volume
            if volume is not None:
                self.prev_volume = volume
            if self.cast.is_idle:
                self.idle_since = self.idle_since or time.monotonic()
            else:
                self.idle_since = None

    def start_familjekoll(self, reason: str, bring_to_front: bool = False) -> None:
        log.info("Startar FamiljeKoll (%s)", reason)
        token = fetch_token(self.cfg)
        if bring_to_front and self.cast.app_id == self.cfg.app_id:
            # Already running (possibly in the background, e.g. under "Media"): restart it so it comes to the front.
            log.info("FamiljeKoll är redan igång – startar om den så att den visas")
            self.cast.quit_app()
            deadline = time.monotonic() + 10
            while self.cast.app_id == self.cfg.app_id and time.monotonic() < deadline:
                time.sleep(0.5)
        launched = threading.Event()
        self.controller.launch(callback_function=lambda ok, _resp: ok and launched.set())
        if not launched.wait(30):
            raise RuntimeError("Hubben startade inte FamiljeKoll inom 30 s")
        # The receiver's namespace appears shortly after launch; retry until the message goes through.
        deadline = time.monotonic() + 20
        while True:
            try:
                self.controller.send_message({"type": "auth", "token": token})
                break
            except Exception:
                if time.monotonic() > deadline:
                    raise
                time.sleep(1)
        with self.lock:
            self.idle_since = None
        log.info("FamiljeKoll visas på %s", self.cfg.hub_name)

    def run(self) -> None:
        was_in_window = False
        last_ping = float("-inf")
        while True:
            self.wake.wait(timeout=30)
            if in_window(datetime.now().time(), self.cfg.keepalive) and time.monotonic() - last_ping >= KEEPALIVE_EVERY_S:
                last_ping = time.monotonic()
                try:
                    ping(self.cfg)
                except Exception as e:
                    log.warning("Keep-alive misslyckades: %s", e)
            self.wake.clear()
            try:
                with self.lock:
                    triggered, restore = self.triggered, self.restore_volume
                    idle_for = time.monotonic() - self.idle_since if self.idle_since else 0
                if triggered:
                    if restore is not None:
                        self.cast.set_volume(restore)
                    self.start_familjekoll("röst", bring_to_front=True)
                    with self.lock:
                        self.triggered = False

                now_in_window = in_window(datetime.now().time(), self.cfg.schedule)
                if now_in_window and not triggered and idle_for >= self.cfg.idle_minutes * 60:
                    self.start_familjekoll("schema")
                elif was_in_window and not now_in_window and self.cast.app_id == self.cfg.app_id:
                    log.info("Schemat slut – stänger FamiljeKoll")
                    self.cast.quit_app()
                was_in_window = now_in_window
            except Exception:
                log.exception("Misslyckades – försöker igen senare")
                with self.lock:
                    self.triggered = False
                time.sleep(10)


def main() -> None:
    import pychromecast

    logging.basicConfig(level=logging.INFO, format="%(levelname)s %(message)s")
    cfg = Config.from_env(dict(os.environ))
    while True:
        casts, browser = pychromecast.get_listed_chromecasts(friendly_names=[cfg.hub_name], discovery_timeout=15)
        if casts:
            break
        browser.stop_discovery()
        log.warning("Hittar inte '%s' på nätverket – försöker igen om 30 s", cfg.hub_name)
        time.sleep(30)
    cast = casts[0]
    cast.wait()
    fmt = lambda w: f"{w[0]:%H:%M}–{w[1]:%H:%M}" if w else "av"  # noqa: E731
    log.info("Ansluten till %s (%s). Trigger-volym %.2f, schema %s, keep-alive %s",
             cfg.hub_name, cast.cast_info.host, cfg.trigger_volume, fmt(cfg.schedule), fmt(cfg.keepalive))
    runner = Runner(cfg, cast)
    if cast.status:
        runner.new_cast_status(cast.status)
    runner.run()


if __name__ == "__main__":
    main()
