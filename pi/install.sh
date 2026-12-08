#!/usr/bin/env bash
# Installs/updates familjekoll-cast on a Raspberry Pi. Run from this folder: ./install.sh
set -euo pipefail
cd "$(dirname "$0")"

sudo apt-get update -qq
sudo apt-get install -y -qq python3-venv

sudo mkdir -p /opt/familjekoll-cast
[ -x /opt/familjekoll-cast/venv/bin/python ] || sudo python3 -m venv /opt/familjekoll-cast/venv
# On a Pi Zero this can take a few minutes (prebuilt packages come from piwheels).
sudo /opt/familjekoll-cast/venv/bin/pip install -q --upgrade "pychromecast==14.1.1"
sudo install -m 644 familjekoll_cast.py /opt/familjekoll-cast/

if [ -f familjekoll-cast.env ]; then
  # Prepared settings (contains the device key): install them and remove the copy from the home folder.
  sudo install -m 600 familjekoll-cast.env /etc/familjekoll-cast.env
  rm -f familjekoll-cast.env
elif [ ! -f /etc/familjekoll-cast.env ]; then
  sudo install -m 600 familjekoll-cast.env.example /etc/familjekoll-cast.env
  echo
  echo ">> Fyll i FK_URL och FK_DEVICE_KEY:  sudo nano /etc/familjekoll-cast.env"
  echo ">> Starta sedan:                     sudo systemctl restart familjekoll-cast"
fi

sudo install -m 644 familjekoll-cast.service /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable familjekoll-cast
sudo systemctl restart familjekoll-cast || true
echo
echo "Klart. Logg: journalctl -u familjekoll-cast -f"
