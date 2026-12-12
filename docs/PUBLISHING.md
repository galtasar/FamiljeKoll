# Publicera FamiljeKoll

Hela appen (API + React-frontend) publiceras genom att publicera **ett projekt**: `src/FamiljeKoll.Api`.
En Release-build kör automatiskt `npm ci && npm run build` och publicerar frontenden som `wwwroot` (se `PublishFrontend` i `FamiljeKoll.Api.csproj`). Node.js (LTS) måste därför finnas installerat där du publicerar.

## Publicera i Rider
1. Högerklicka `FamiljeKoll.Api` → **Publish**.
2. Välj profilen **FolderProfile** (mapp) eller lägg till en **Azure App Service**-profil och välj din App Service.
3. Publicera. Mappalternativet hamnar i `src/FamiljeKoll.Api/bin/Release/net11.0/publish/` och kan zip-deployas.

Från terminal: `dotnet publish src/FamiljeKoll.Api -c Release -o publish`
(lägg till `-p:SkipFrontendBuild=true` om frontenden redan är byggd).

## Azure (du skapar resurserna)
- **App Service** (Linux, .NET 11). Ingen separat databas: SQLite-filen ligger på App Services beständiga lagring (`/home/data`).
  Kör bara **en** instans (Free/Basic utan skalning).

### App Service → Environment variables
| Namn | Värde |
|---|---|
| `ConnectionStrings__DefaultConnection` | `Data Source=/home/data/familjekoll.db` (app setting, inte under "Connection strings") |
| `Authorization__AllowedEmails__0`, `__1`, … | E-postadresser som får använda appen |
| `Authentication__Google__ClientId` / `__ClientSecret` | Från Google Cloud Console (valfritt) |
| `Authentication__Microsoft__ClientId` / `__ClientSecret` | Från Entra ID app registration (valfritt) |
| `Cast__DeviceKeys__solbritt` | Hemlig nyckel för Raspberry Pi:n (röststart, se `PI.md`). Minst 32 tecken, valfritt |
| `Cast__ApplicationId` | Behövs normalt inte: `2F006512` ligger i `appsettings.Production.json` (ej hemligt). Sätt bara för att åsidosätta |

Minst en inloggningsleverantör måste konfigureras. Redirect-URI:er:
- Google: `https://<din-app>.azurewebsites.net/signin-google`
- Microsoft: `https://<din-app>.azurewebsites.net/signin-microsoft`

`Authentication__DisableAuth` fungerar **bara** i Development och ska aldrig sättas i Azure.

### Cast till Nest Hub (valfritt)
1. Registrera dig på https://cast.google.com/publish (engångsavgift 5 USD).
2. *Add new application* → **Custom Receiver**, URL `https://<din-app>.azurewebsites.net/cast.html`. Publicera **inte** appen.
3. Application ID (`2F006512`) ligger i `src/FamiljeKoll.Api/appsettings.Production.json`. Lokalt (Development) visas ingen Cast-knapp, eftersom mottagaren alltid hämtar data från Azure.
4. *Add new device*: Nest Hubbens serienummer. Vänta ~15 min tills status är *Ready for testing* och starta om Hubben.
5. Öppna appen i Chrome (dator/Android) på samma nätverk → Cast-ikonen i toppfältet → välj Hubben.
Felsökning: `chrome://inspect` → *Configure* → `<hubbens-ip>:9222` (endast registrerade testenheter).

### Databas, migrationer och säkerhetskopior
- **Migrationer** körs automatiskt när appen startar. Innan dess kopieras databasen till `/home/data/backups/pre-migration-<tid>.db`.
- **Säkerhetskopia** görs dagligen (när appen är vaken) till `/home/data/backups/familjekoll-<tid>.db`; de 14 senaste sparas.
- **Ladda ner en kopia:** Azure-portalen → App Service → *Advanced Tools (Kudu)* → *Go* → *Bash* eller *File Manager* →
  `/home/data/backups/` → ladda ner. Gör det då och då och spara på annat ställe (skyddar om hela App Service försvinner).
- **Återställa:** stoppa appen, ersätt `/home/data/familjekoll.db` med en kopia, starta appen.
- **Keep-alive:** App Service Free somnar efter ~20 min. Raspberry Pi:n anropar appen var 10:e minut 06–22 (`FK_KEEPALIVE`, se `PI.md`).
- **Inloggning:** cookien är persistent och gäller i 30 dagar (förlängs vid användning). Dataskyddsnycklarna som signerar den sparas i `/home/data/keys` (mappen `keys` bredvid databasen; kan åsidosättas med `DataProtection__KeyDirectory`). Radera inte mappen – då loggas alla ut och Cast-tokens ogiltigförklaras.

Ny migration:
```
dotnet dotnet-ef migrations add <Namn> --project src/FamiljeKoll.Repository --startup-project src/FamiljeKoll.Api
```

## Lokalt
- **Aspire:** kör `FamiljeKoll.AppHost` (ingen Docker behövs; databasen är en fil i `%LOCALAPPDATA%\FamiljeKoll`). Startar API (utan inloggning) och Vite-frontenden; öppna `ui` i Aspire-dashboarden.
- **Manuellt:** starta API (`https`-profilen, port 5018/7227) och kör `npm run dev` i `frontend/familjekoll-ui`.
