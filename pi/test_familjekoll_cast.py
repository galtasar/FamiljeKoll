import threading
import unittest
from datetime import time as dtime
from types import SimpleNamespace

from familjekoll_cast import Config, Runner, in_window, is_trigger, parse_window


class HelperTests(unittest.TestCase):
    def test_parse_window(self):
        self.assertIsNone(parse_window(""))
        self.assertEqual(parse_window("06:30-21:00"), (dtime(6, 30), dtime(21, 0)))
        with self.assertRaises(ValueError):
            parse_window("07:00-07:00")

    def test_in_window_same_day_and_over_midnight(self):
        day = parse_window("06:30-21:00")
        self.assertTrue(in_window(dtime(6, 30), day))
        self.assertFalse(in_window(dtime(21, 0), day))
        self.assertFalse(in_window(dtime(3, 0), day))
        night = parse_window("22:00-02:00")
        self.assertTrue(in_window(dtime(23, 0), night))
        self.assertTrue(in_window(dtime(1, 0), night))
        self.assertFalse(in_window(dtime(12, 0), night))
        self.assertFalse(in_window(dtime(12, 0), None))

    def test_is_trigger_matches_hub_float(self):
        self.assertTrue(is_trigger(0.07000000029802322, 0.07))  # value reported by a real Nest Hub
        self.assertFalse(is_trigger(0.1, 0.07))
        self.assertFalse(is_trigger(None, 0.07))

    def test_config_requires_url_and_key(self):
        with self.assertRaises(SystemExit):
            Config.from_env({"FK_URL": "https://x"})
        cfg = Config.from_env({"FK_URL": "https://x/", "FK_DEVICE_KEY": "k", "FK_SCHEDULE": "06:30-21:00"})
        self.assertEqual(cfg.url, "https://x")
        self.assertEqual(cfg.app_id, "2F006512")
        self.assertEqual(cfg.schedule, (dtime(6, 30), dtime(21, 0)))
        self.assertIsNone(cfg.keepalive)
        cfg = Config.from_env({"FK_URL": "https://x", "FK_DEVICE_KEY": "k", "FK_KEEPALIVE": "06:00-22:00"})
        self.assertEqual(cfg.keepalive, (dtime(6, 0), dtime(22, 0)))


class FakeCast:
    is_idle = True

    def register_handler(self, _controller): pass
    def register_status_listener(self, _listener): pass


class TriggerTests(unittest.TestCase):
    def setUp(self):
        try:
            import pychromecast  # noqa: F401
        except ImportError:
            self.skipTest("pychromecast saknas")
        self.runner = Runner(Config(url="https://x", device_key="k"), FakeCast())

    def status(self, volume):
        self.runner.new_cast_status(SimpleNamespace(volume_level=volume))

    def test_trigger_remembers_previous_volume_and_fires_once(self):
        self.status(0.33)
        self.status(0.07)
        self.assertTrue(self.runner.triggered)
        self.assertEqual(self.runner.restore_volume, 0.33)
        self.runner.triggered = False
        self.status(0.07)  # still at trigger volume: no new trigger
        self.assertFalse(self.runner.triggered)
        self.status(0.33)
        self.status(0.07)
        self.assertTrue(self.runner.triggered)

    def test_already_at_trigger_volume_when_connecting_does_not_fire(self):
        self.status(0.07)
        self.assertFalse(self.runner.triggered)
        self.status(0.33)
        self.status(0.07)
        self.assertTrue(self.runner.triggered)
        self.assertEqual(self.runner.restore_volume, 0.33)

    def test_other_volumes_do_not_trigger(self):
        for v in (0.1, 0.3, 0.5):
            self.status(v)
        self.assertFalse(self.runner.triggered)
        self.assertIsInstance(self.runner.wake, threading.Event)


if __name__ == "__main__":
    unittest.main()
