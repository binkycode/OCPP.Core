# Migratieplan: OCPP.Core van Azure naar de Raspberry Pi (srvrasp05)

Opgesteld 2026-11-11. Doel: de OCPP-server en de Management-webapp, die nu op Azure draaien
(resourcegroepen `LaadpaalZwevegem` en `lsoft-ocpp-svr_group`, webapps `lsoft-ocpp-svr` en
`lsoft-ocpp-mgt`, plus Azure SQL), op de Pi laten draaien, met dezelfde aanpak als
HomeControl, Huishoudboek en FienFit.

## 1. Uitgangssituatie

**Pi (srvrasp05, 192.168.0.160)**: Pi 5, 4 GB RAM, 32-bit userland (armhf), tijdzone Europe/Brussels.
Er is ongeveer 2,9 GB RAM vrij, de belasting is ongeveer 0,1, er is 20 GB vrij op de SD-kaart en 14 GB op
de USB-stick (`/mnt/data`). De poorten 8081, 8082 en 8445 zijn vrij. Andere apps gebruiken de poorten
5080, 5081, 5100 en 5443, en via Tailscale serve de poorten 443, 8443 en 8444.

**Laadpaal**: Alfen Eve Single Pro-line (`ace0334844`), 192.168.0.241, bedraad, firmware 7.4.5,
OCPP 1.6. Hij gebruikt Security Profile 0 en de CSMS URL `ws://lsoft-ocpp-svr.azurewebsites.net/OCPP`
in Network Profile 1. Laadpaal en Pi zitten op hetzelfde LAN.

**Code (fork van upstream OCPP.Core, nu .NET 8, wordt .NET 10)**:
- `OCPP.Core.Server`: websocket-endpoint `/OCPP` en een API die Management gebruikt (`ServerApiUrl`, `ApiKey`).
- `OCPP.Core.Management`: web-UI. In de fork zijn daar Hangfire, een Excel-export per kwartaal via e-mail
  (`EmailExcelExportService`, ClosedXML) en `CregPriceService` aan toegevoegd.
- De database kan al zowel SQL Server als SQLite gebruiken (`DbContextExtensions`). Er zit geen ruwe SQL in de fork.
- **Wat SQL Server nodig heeft**: `Hangfire.SqlServer` (`Management/Startup.cs`, `UseSqlServerStorage`).
- De CI bouwt op `windows-latest` en deployt via een publish profile naar Azure. Dat moet worden vervangen.

**Azure (bekeken 2026-11-11, abonnement LSoft-DEV, tenant "Standaardmap" met MFA, dus aanmelden met
`az login --tenant 8a411eba-397d-4120-b9b2-9a9923de60dd`)**:

| Resource | Groep | Details |
|---|---|---|
| Webapp `lsoft-ocpp-svr` | lsoft-ocpp-svr_group | Windows, .NET 8, websockets aan, httpsOnly uit, AlwaysOn uit. Draait op plan `ASP-LaadpaalZwevegem-b24a` (**F1 Free**) |
| Webapp `lsoft-ocpp-mgt` | LaadpaalZwevegem | Windows, .NET 8, httpsOnly aan, AlwaysOn uit. Draait op plan `ASP-lsoftocppsvrgroup-9b39` (**F1 Free**). De plannen zitten dus kruiselings in elkaars groep |
| SQL-server `lsoft-ocpp-sql` / db `lsoft-ocpp-core-db` | LaadpaalZwevegem | **Basic** (5 DTU, max 2 GB, geo-redundante back-up), **~118 MB in gebruik**. Firewall: "Allow Azure services" en één oud client-IP uit 2023 |
| Application Insights `lsoft-ocpp-svr` en `lsoft-ocpp-mgt` | beide | met Smart Detection-alertregels en een action group |
| Managed identity `lsoft-ocpp-mgt-id-9552` | LaadpaalZwevegem | waarschijnlijk voor de GitHub-deploy aangemaakt |

Kosten: Azure geeft voor dit abonnement geen bedragen per resource terug. Op basis van de lijstprijzen
kost alleen de SQL Basic-database iets, ongeveer €4–5 per maand. De App Service-plannen zijn gratis (F1),
en Application Insights blijft vermoedelijk binnen de gratis hoeveelheid.

**App settings op Azure** die naar `appsettings.Production.json` op de Pi moeten. Neem de waarden over uit
de portal of met `az webapp config appsettings list`, maar zet ze niet in de repo:
- **Server**:
  - `ApiKey`
  - connection string `SqlServer`, alleen nodig voor de datamigratie
- **Management**:
  - `ApiKey` en `ServerApiUrl`
  - `SmtpSettings:Password`
  - `Users:0:UserName`, `Users:0:Password` en `Users:0:Administrator`
  - `Users:1:Password`. De gebruikersnaam blijft `user` uit de repo.
  - connection strings `SqlServer` en `HangfireDb`
- **De `APPLICATIONINSIGHTS_*`- en `XDT_*`-instellingen** zijn alleen voor Azure en verhuizen niet mee.

## 2. Doelarchitectuur

```
Alfen ──ws://192.168.0.160:8081/OCPP──► OCPP.Core.Server  (LAN, 0.0.0.0:8081)
                                               │  SQLite /mnt/data/ocpp/OCPP.Core.sqlite
                                               ▲
                     http://127.0.0.1:8081/API │
jij (Tailscale) ──https://srvrasp05…:8445──► OCPP.Core.Management (127.0.0.1:8082)
                                                  Hangfire-storage: SQLite /mnt/data/ocpp/hangfire.sqlite
```

- Beide apps worden **self-contained `linux-arm`** gebouwd op GitHub (`ubuntu-latest`), net als Huishoudboek.
  Op de Pi is dan geen .NET-runtime nodig.
- Deploy gebeurt via een **pull-timer op de Pi**. GitHub ondersteunt geen ARM32-runners, dus dezelfde
  aanpak als `huishoudboek-deploy` met health-check en rollback.
- **Server**: luistert op het LAN, want de laadpaal moet erbij kunnen. Alleen `/OCPP` en `/API` worden daar
  aangeboden, en `/API` is beveiligd met de `ApiKey`.
- **Management**: alleen lokaal bereikbaar en naar buiten via `tailscale serve --https=8445`, alleen binnen de tailnet.
- **Data en back-ups** staan op de USB-stick, met een nachtelijke back-up zoals bij Huishoudboek.

## 3. Codewijzigingen (in een branch, bijvoorbeeld `feature/pi-hosting`)

0. **Upgrade naar .NET 10** (als eerste, aparte commit)
   - Alle projecten in `OCPP.Core.sln` krijgen `net10.0`, ook `Extensions/*` en `Simulators`, voor zover die
     in de solution zitten.
   - `Microsoft.EntityFrameworkCore.*` naar 10.x en de overige pakketten naar hun laatste stabiele versie
     (Hangfire 1.8.x, ClosedXML, CsvHelper, Karambolo.Extensions.Logging.File).
   - EF Core 10 ziet het model mogelijk iets anders dan de bestaande snapshot. Controleer met
     `dotnet ef migrations add Net10Check` dat de migratie leeg is, en gooi ze daarna weer weg.
   - .NET 10 draait al op deze Pi (Huishoudboek, self-contained `linux-arm`), dus voor armhf is dat bewezen.
   - Dezelfde stap doen voor upstream-code is niet nodig: de fork wordt niet meer gesynchroniseerd binnen
     deze migratie.

1. **Hangfire-storage configureerbaar maken**
   - Pakket `Hangfire.Storage.SQLite` toevoegen. Geef de voorkeur aan `Hangfire.InMemory` als uitvallen
     van de geplande job na een herstart aanvaardbaar is. Omdat de recurring job bij elke start opnieuw
     via `AddOrUpdate` wordt geregistreerd, volstaat in-memory eigenlijk. Een gemiste run tijdens een
     herstart op het exacte cron-moment is het enige risico.
   - In `Startup.cs` een storagekeuze maken: `SqlServer` als `HangfireDb` een SQL Server-string is,
     anders SQLite of InMemory. `Hangfire.SqlServer` kan dan blijven voor wie lokaal op Windows test.
2. **Geheimen uit de repo halen**
   - Het wachtwoord van het Hangfire-dashboard (`PasswordClear`) staat hardcoded in `Startup.cs`. Verplaats
     het naar configuratie en wijzig het, want het staat in de git-historie.
   - `ApiKey`, `SmtpSettings` en connection strings komen alleen in `appsettings.Production.json` op de Pi
     (untracked, net als bij HomeControl). Verander de `ApiKey` bij de overstap.
3. **Paden configureerbaar maken die nu Windows-defaults hebben**: `MessageDumpDir` (`c:\temp\OCPP`)
   leegmaken of op `/mnt/data/ocpp/dump` zetten, en de `Logging:File:BasePath` naar `/mnt/data/ocpp/logs`
   zetten of naar de journal laten gaan.
4. **Logvolume beperken**: zet `DbMessageLog` op `1`. Op `2` komt elke MeterValue van de Alfen in de
   database. Zet het OCPP-loglevel in productie op `Information` in plaats van `Trace`.
5. **ClosedXML op Linux**: de Excel-export eenmalig testen op de Pi. `AdjustToContents` heeft fonts nodig;
   er staan er 164 op de Pi, dus dat zal waarschijnlijk gewoon werken.
6. **CI**: een nieuwe workflow `build-pi.yml` op `ubuntu-latest` die beide projecten publiceert met
   `-r linux-arm --self-contained true` als twee artefacten (`ocpp-server`, `ocpp-mgmt`). De oude
   Azure-workflows uitschakelen of verwijderen pas na de overstap (zie stap 7).
7. **`deploy/`-map** naar het voorbeeld van Huishoudboek:
   - `OCPP.Server.service` (`ASPNETCORE_URLS=http://0.0.0.0:8081`, `RequiresMountsFor=/mnt/data`)
   - `OCPP.Management.service` (`ASPNETCORE_URLS=http://127.0.0.1:8082`)
   - `ocpp-deploy.sh`, `.service` en `.timer` (pull van de laatste geslaagde build, health-check en rollback)
   - `ocpp-backup.sh`, `.service` en `.timer` (SQLite `.backup` naar `/mnt/data/ocpp/backups` en `~/ocpp-backups`)
   - `appsettings.Production.example.json` voor beide apps
   - `README.md` met installatiestappen

### Status fase A (2026-11-11, branch `feature/pi-hosting`, gecommit)

Klaar en getest:
- **Upgrade naar .NET 10**: alle projecten gebruiken `net10.0`. EF Core en Microsoft.Extensions staan op 10.0.15,
  Newtonsoft.Json op 13.0.4 en Hangfire op 1.8.25.
  - Karambolo.Extensions.Logging.File blijft bewust op 3.6.3: 4.x is een major-upgrade met mogelijke
    wijzigingen in de configuratie.
  - **Wat EF Core 10 veranderde**: `Migrate()` gooit sinds EF 9 een fout bij een afwijkend model. Bij deze code
    is dat altijd zo, want de snapshot is voor SQL Server en mist de FK van ConnectorStatus naar ChargePoint
    (dat is al zo in upstream). Daarom wordt `PendingModelChangesWarning` genegeerd in `DbContextExtensions`.
    Dat is hetzelfde gedrag als EF 8. Er is bewust geen nieuwe migratie toegevoegd.
- **Hangfire**: SQL Server-storage als `ConnectionStrings:HangfireDb` gezet is, anders `Hangfire.InMemory`.
  Het dashboard wordt alleen aangeboden als `Hangfire:DashboardUser` en `Hangfire:DashboardPassword`
  geconfigureerd zijn. Het hardcoded wachtwoord is weg.
- **DataProtection**: het pad komt nu uit `DataProtectionKeysPath` in plaats van het hardcoded Azure-pad.
- **HTTPS-endpoint met localhost.pfx** verplaatst naar `appsettings.Development.json`, zodat productie alleen
  HTTP gebruikt, op de poort die de config opgeeft.
- **Azure-workflows** draaien niet meer automatisch bij een push, alleen nog via `workflow_dispatch`. Zo
  belandt de .NET 10-code niet per ongeluk op Azure.
- **Nieuwe workflow `build-pi.yml`**: publish als self-contained `linux-arm`, met artefacten `ocpp-server`
  en `ocpp-mgmt`. Geen single-file.

Lokale test (Windows, SQLite, in-memory Hangfire) met een gesimuleerde OCPP 1.6-sessie: BootNotification,
StatusNotification, Authorize, StartTransaction, MeterValues, StopTransaction en Heartbeat werden allemaal
aanvaard. De transactie stond in SQLite en was zichtbaar in de Management-UI. Inloggen en het
Hangfire-dashboard (401 zonder en 200 met credentials, recurring job aanwezig) werkten ook.

Rooktest op de Pi: de linux-arm-build van de Server start met SQLite, antwoordt op `/` en gebruikt ~95 MB RSS.

Nog niet getest: de Excel-export per mail (ClosedXML op Linux). Die zou echt een mail versturen, dus dat
gebeurt in fase C via het dashboard.

**Configuratie die op de Pi nodig is** (`appsettings.Production.json`, fase B):
- **Server**:
  - `ConnectionStrings:SqlServer` = `""`
  - `ConnectionStrings:SQLite` = `Filename=/mnt/data/ocpp/OCPP.Core.sqlite`
  - `Kestrel:Endpoints:Http:Url` = `http://0.0.0.0:8081`
  - `MessageDumpDir` = `""`
  - `DbMessageLog` = `1`
  - een nieuwe `ApiKey`
- **Management**:
  - dezelfde connection strings, plus `ConnectionStrings:HangfireDb` = `""`
  - `Kestrel:Endpoints:Http:Url` = `http://127.0.0.1:8082`
  - `ServerApiUrl` = `http://127.0.0.1:8081/API`
  - dezelfde nieuwe `ApiKey`
  - `DataProtectionKeysPath` = `/mnt/data/ocpp/keys`
  - `Hangfire:DashboardUser` en `Hangfire:DashboardPassword`
  - `SmtpSettings`
  - `Users` met echte wachtwoorden. De repo bevat nog de upstream-defaults `admin`/`t3st`.
- **Logbestanden** komen standaard in `Logs/` naast de app. Zet `Logging:File:BasePath` op `/mnt/data/ocpp/logs`.

## 4. Datamigratie Azure SQL → SQLite

Tool: **`tools/OCPP.Core.Migrate`**. Die zit bewust niet in de solution, dus CI bouwt hem niet. De tool doet het volgende:

1. Hij maakt het doelbestand aan vanaf `SQLite/OCPP.Core.Empty.sqlite` en voert `Migrate()` uit, zoals de Server dat doet.
2. Hij controleert of de bron geen kolommen heeft die het EF-model niet kent. Anders stopt hij.
3. Hij kopieert `ChargePoint` → `ChargeTags` → `ConnectorStatus` → `Transactions` → `MessageLog`, in porties van
   5 000 rijen, **met behoud van alle primaire sleutels**.
4. Hij controleert bron en doel tegen elkaar:
   - aantallen per tabel
   - hoogste `TransactionId` en `LogId`
   - aantal open transacties
   - geladen energie per laadpaal
   - de laatste transactie veld per veld

Daarna toont hij `sqlite_sequence`, zodat nieuwe ID's verder tellen na de gekopieerde.

Uitvoeren op de pc. De connection string komt rechtstreeks uit Azure en wordt nergens getoond:

```bash
AZ="/c/Program Files/Microsoft SDKs/Azure/CLI2/wbin/az.cmd"
export OCPP_SOURCE=$("$AZ" webapp config connection-string list -g lsoft-ocpp-svr_group -n lsoft-ocpp-svr -o json   | python -I -c "import json,sys;d=json.loads(sys.stdin.buffer.read().decode('utf-8-sig'));e=[x for x in d if x['name']=='SqlServer'][0]['value'];print(e['value'] if isinstance(e,dict) else e)")
dotnet run --project tools/OCPP.Core.Migrate -c Release -- SQLite/OCPP.Core.Empty.sqlite <doel>.sqlite
```

- Firewall: de regel `ClientIp-2023-12-27_19-50-1` (213.118.165.134) is nog steeds het huidige thuis-IP. Een
  extra regel is dus niet nodig zolang dat IP niet verandert.
- De Hangfire-tabellen en `__EFMigrationsHistory` uit de bron worden bewust niet gekopieerd.

## 5. Uitrol in fases

| Fase | Wat | Laadpaal nog op Azure? |
|---|---|---|
| A | Codewijzigingen 3.0–3.6 lokaal testen met SQLite | ja |
| B | `build-pi.yml` en `deploy/` mergen, services en timers op de Pi installeren, met een **lege** SQLite-database | ja |
| C | Proefmigratie van de data naar de Pi, Management-UI nakijken, Excel-export eenmaal handmatig starten | ja |
| D | **Overstap** (zie §6) | nee |
| E | Een week parallel beschikbaar laten: Azure stopt met ontvangen, maar wordt nog niet verwijderd | nee |
| F | Azure opruimen (zie §7) | nee |

**Fase A en B: klaar (2026-11-11).** PR #1 is gemerged. Op de Pi draaien `OcppServer` en `OcppManagement`, met de
`ocpp-deploy`- en `ocpp-backup`-timers en `tailscale serve` op :8445. De deploy, de back-up (USB, SD en
OneDrive), de login met de Azure-gebruikers, de API-koppeling en Hangfire zijn allemaal getest.

**Fase C: klaar (2026-11-11).** De proefmigratie duurde 5 minuten en alle controles waren OK:

| Tabel | Rijen |
|---|---|
| ChargePoint | 1 (`ENECO_G45102`, "Laadpaal 1 Zwevegem") |
| ChargeTags | 3 |
| ConnectorStatus | 1 |
| Transactions | 1 463 (hoogste ID 1 465) |
| MessageLog | 499 567 |

- De SQLite-database is 49 MB en geladen energie in totaal 12 831,822 kWh, identiek in bron en doel.
- Er zijn 3 "open" transacties zonder StopTime (ID 842, 1175 en 1224, uit 2025–2026). Die staan ook zo op Azure:
  het zijn oude, nooit afgesloten sessies en geen gevolg van de migratie.
- De proefdatabase staat op de Pi (`/mnt/data/ocpp/OCPP.Core.sqlite`, de lege versie staat als `.leeg` ernaast).
- De Management-UI toont de laadpaal, de tags en de transacties correct. Pagina's laden in 0,1–0,2 s.
- De Excel-export is via Hangfire handmatig gestart: de job is geslaagd en de mail is verstuurd naar
  f.loyson@telenet.be. **Controleer of die aankwam en of het Excel-bestand klopt.**
- **Opgelet:** zolang Azure en de Pi allebei draaien, versturen ze op 1 januari om 18:00 allebei de
  kwartaalmail. Doe de overstap dus vóór 1 januari 2027.

**Fase D: overstap gedaan (2026-11-11).**

| Tijd | Stap |
|---|---|
| 17:01 | Status van Azure: laadpaal online, connector Available, geen sessie bezig. Beide Azure-webapps gestopt |
| 17:02–17:07 | Definitieve migratie, alle controles OK (1 463 transacties, 499 568 logregels, 12 831,822 kWh) |
| 17:08 | Database op de Pi gewisseld. De proefversie staat als `OCPP.Core.sqlite.proef` ernaast |
| ~17:09 | CSMS URL in ACE omgezet. De laadpaal kwam pas na een paar minuten door |
| 17:10:22 | Laadpaal verbonden met de Pi: BootNotification en StatusNotifications, connector Available, meterstand 15 020,656 |

Nog te doen: een echte laadsessie met badge (stap 6 hieronder), en daarna fase E.

## 6. Overstap (fase D), ongeveer 30 minuten, als er niet geladen wordt

1. Controleren dat er geen actieve laadsessie is, in de Azure Management-UI of in de Alfen-app.
2. Beide Azure-webapps **stoppen**. Zo komt er geen nieuwe data meer binnen en vertrekt er geen dubbele kwartaalmail:
   ```bash
   az webapp stop -g lsoft-ocpp-svr_group -n lsoft-ocpp-svr
   az webapp stop -g LaadpaalZwevegem -n lsoft-ocpp-mgt
   ```
3. Definitieve datamigratie draaien (§4) naar een nieuw bestand. Alle controles moeten OK zijn.
4. Het bestand op de Pi zetten:
   ```bash
   scp <doel>.sqlite srvrasp05:/mnt/data/ocpp/OCPP.Core.sqlite.nieuw
   ssh -t srvrasp05 'cd /mnt/data/ocpp && sudo systemctl stop OcppManagement OcppServer && mv OCPP.Core.sqlite OCPP.Core.sqlite.proef && rm -f OCPP.Core.sqlite-wal OCPP.Core.sqlite-shm && mv OCPP.Core.sqlite.nieuw OCPP.Core.sqlite && sudo systemctl start OcppServer OcppManagement'
   ```
5. In **ACE Service Installer** → Connectivity → Network Profile 1 → CSMS URL
   `ws://192.168.0.160:8081/OCPP` invullen (Security Profile blijft 0) en **Save**.
   De oude URL is `ws://lsoft-ocpp-svr.azurewebsites.net/OCPP`.
6. Controleren:
   - In `journalctl -u OcppServer -f` verschijnen een BootNotification en daarna Heartbeats.
   - De laadpaal staat online in de Management-UI.
   - Een RFID-badge aanbieden en een korte laadsessie starten en stoppen. Die transactie verschijnt
     dan met ID 1 466 of hoger in de UI.

**Terugdraaien:** CSMS URL terugzetten naar Azure, `lsoft-ocpp-svr` weer starten. Sessies die in de
tussentijd op de Pi zijn geregistreerd, moet je dan handmatig overzetten. Hou de periode tussen overstap
en een eventuele terugkeer dus kort.

## 7. Opruimen in Azure (fase F, na ongeveer een week zonder problemen)

1. Eindexport (`.bacpac`) van de Azure SQL-database bewaren, bijvoorbeeld op `/mnt/data/ocpp/archive` en ook
   off-site.
2. Beide resourcegroepen bevatten alleen OCPP-resources (zie §1). Je kan `LaadpaalZwevegem` en
   `lsoft-ocpp-svr_group` dus in hun geheel verwijderen. Geen Service Bus aanwezig.
3. GitHub-secrets `AZUREAPPSERVICE_PUBLISHPROFILE_*` verwijderen.

### Status fase F (2026-11-28): klaar

- Bacpac `lsoft-ocpp-core-db-2026-11-28.bacpac` (5,4 MB, SHA256 `282544dc…6c0693`) staat op
  `/mnt/data/ocpp/archive` (met `SHA256SUMS`) en age-versleuteld op `hbonedrive:OCPP-backups/archive/`.
  Gemaakt met SqlPackage en een Entra-token (de gebruiker werd daarvoor Entra-admin op de server).
- Resourcegroepen `LaadpaalZwevegem` en `lsoft-ocpp-svr_group` verwijderd. Daarmee zijn ook de webapps,
  App Service-plannen, SQL-server (met de oude firewallregel), Application Insights en de managed identity weg.
- Alle `AZUREAPPSERVICE_*`-secrets verwijderd uit de GitHub-repo, en de workflows
  `main_lsoft-ocpp-mgt.yml` en `main_lsoft-ocpp-svr.yml` geschrapt. Alleen `build-pi.yml` blijft over.
- Terugdraaien naar Azure kan niet meer. Herstellen kan alleen nog vanaf de Pi-back-ups of de bacpac.

## 8. Openstaande punten en risico's

- **De Azure-database** (~118 MB, Basic) is bekeken, zie §1. Voor de migratie moet je tijdelijk een
  firewallregel toevoegen voor je huidige publieke IP. Verwijder de oude regel `ClientIp-2023-12-27_19-50-1`.
- **Is de GitHub-repo publiek?** Zo ja, dan zijn de `ApiKey` en het Hangfire-wachtwoord in de historie
  sowieso te beschouwen als gelekt. Daarom vervangen we ze (3.2).
- **Afhankelijkheid van de Pi**: als de Pi uitvalt, laadt de Alfen nog wel (afhankelijk van de
  autorisatie-instellingen voor offline gebruik), maar worden sessies pas geregistreerd als de verbinding
  terug is. Controleer in ACE de instellingen voor offline autorisatie en "Local Authorization List".
- **Geen off-site back-up** op de Pi, net als bij Huishoudboek. Overweeg dat voor alle apps samen op te lossen.
- **Firewall**: op de Pi lijkt er geen firewall actief. Poort 8081 is dan voor het hele LAN open. Dat is
  aanvaardbaar, want het is alleen OCPP plus een API met een sleutel, maar je kan het met nftables beperken
  tot 192.168.0.241.
- **Upstream**: de fork loopt achter op `upstream/main` (juli 2025). Synchroniseren hoort niet bij deze migratie.
