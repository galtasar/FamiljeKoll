# FamiljeKoll på Nest Hub via Raspberry Pi

En Raspberry Pi i hemnätverket startar FamiljeKoll på Nest Hubben:
- **Röst:** "Hey Google, veckoschemat" → en Google Home-rutin sätter Hubbens volym till 7 % → Pi:n ser det,
  återställer volymen och castar FamiljeKoll. (Hubbens knappar går i steg om 10 %, så 7 % uppstår inte av misstag.)
- **Schema (valfritt, av som standard):** med `FK_SCHEDULE` (t.ex. `06:30-21:00`) castas FamiljeKoll när Hubben varit
  ledig i 5 minuter inom fönstret, och stängs när fönstret tar slut.

- **Keep-alive:** `FK_KEEPALIVE` (t.ex. `06:00-22:00`) – Pi:n anropar FamiljeKoll var 10:e minut så att App Service
  (gratisplan) inte somnar och veckan visas direkt.

Pi:n loggar in med en egen nyckel som **endast** kan bytas mot samma begränsade cast-token som Hubben får
(se `GUARDRAILS.md` §5). Tas nyckeln bort slutar Pi:ns tokens att fungera.

Byggt för: Nest Hub 2nd gen, Raspberry Pi Zero WH med Raspberry Pi OS Lite 32 bit (Debian 13).

## 1. Nyckel på servern
1. Skapa en nyckel (minst 32 tecken), t.ex. på Pi:n: `openssl rand -hex 32`
2. App Service → Environment variables: `Cast__DeviceKeys__solbritt` = nyckeln. Spara (appen startar om).

## 2. Installera på Pi:n
Från datorn (i repo-roten):
```
scp -r pi <användare>@solbritt.lan:~/familjekoll-cast
ssh <användare>@solbritt.lan
cd ~/familjekoll-cast && ./install.sh
sudo nano /etc/familjekoll-cast.env      # FK_URL och FK_DEVICE_KEY, ev. FK_SCHEDULE
sudo systemctl restart familjekoll-cast
journalctl -u familjekoll-cast -f        # ska visa "Ansluten till Hall …"
```
Uppdatera: kopiera mappen igen och kör `./install.sh` (inställningarna i `/etc/familjekoll-cast.env` behålls).

## 3. Rutin i Google Home-appen
Automatiseringar → Lägg till → Hushåll:
- **Startare:** "När jag säger till Google…" → t.ex. `veckoschemat`. Undvik inbyggda kommandon
  (t.ex. "att göra", "visa", "påminn") – de går före rutinen. "familjekoll" uppfattades ofta fel.
- **Åtgärd:** Justera Google-enheter → Volym → **7 %** → välj Nest Hubben (Hall)

Testa: "Hey Google, veckoschemat". Assistenten svarar kort, och efter några sekunder visas veckan och volymen är tillbaka.

Stänga: "Hey Google, stopp", svep in från vänsterkanten, eller *Sluta casta* i Google Home-appen.

## Felsökning
- `journalctl -u familjekoll-cast -n 50` – senaste händelserna.
- "Hittar inte 'Hall'": `FK_HUB_NAME` måste matcha namnet i Google Home-appen exakt.
- HTTP 401 vid start: `FK_DEVICE_KEY` matchar inte `Cast__DeviceKeys__solbritt` (eller nyckeln är kortare än 32 tecken).
- Ge Pi:n fast IP (DHCP-reservation) så den alltid hittas för felsökning.

Enhetstester för logiken: `cd pi && python3 -m unittest` (kräver pychromecast).
