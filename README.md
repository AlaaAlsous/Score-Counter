# ScoreCounter (Poängräknaren)

![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)
![C#](https://img.shields.io/badge/C%23-239120?logo=csharp&logoColor=white)
![ASP.NET Core](https://img.shields.io/badge/ASP.NET%20Core-5C2D91?logo=dotnet&logoColor=white)
![Blazor WebAssembly](https://img.shields.io/badge/Blazor%20WebAssembly-512BD4?logo=blazor&logoColor=white)
![SignalR](https://img.shields.io/badge/SignalR-512BD4?logo=dotnet&logoColor=white)
![Entity Framework Core](https://img.shields.io/badge/EF%20Core-68217A?logo=dotnet&logoColor=white)
![SQLite](https://img.shields.io/badge/SQLite-003B57?logo=sqlite&logoColor=white)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-4169E1?logo=postgresql&logoColor=white)
![Docker](https://img.shields.io/badge/Docker-2496ED?logo=docker&logoColor=white)
![Azure App Service](https://img.shields.io/badge/Azure%20App%20Service-0078D4?logo=microsoftazure&logoColor=white)
![Azure SQL Database](https://img.shields.io/badge/Azure%20SQL%20Database-CC2927?logo=microsoftsqlserver&logoColor=white)
![Azure Key Vault](https://img.shields.io/badge/Azure%20Key%20Vault-0078D4?logo=microsoftazure&logoColor=white)
![License](https://img.shields.io/badge/License-MIT-green)

<p align="center">
  <img src="Images/CreateMatch.png" width="300"/>
</p>

<p align="center">
  <img src="Images/Match.png" width="300"/>
</p>

<p align="center">
  <img src="Images/GoToMatch.png" width="300"/>
</p>

<p align="center">
  <img src="Images/Final Results.png" width="300"/>
</p>

## Beskrivning

ScoreCounter är en realtidsapplikation för att skapa och hantera matcher med spelare och poäng.

Systemet låter användare skapa matcher, lägga till spelare och uppdatera poäng i realtid med hjälp av SignalR.
Alla ändringar uppdateras direkt i alla anslutna klienter.

Systemet låter användare:

- Skapa matcher med valfritt spelnamn, startpoäng, målpoäng och max spelare
- Välja "högst poäng vinner" eller "lägst poäng vinner"
- Lägga till och ta bort spelare (med bekräftelsedialog)
- Uppdatera poäng i realtid med knappar (-1, -5, +1, +5) eller anpassad poäng
- Se poänghistorik per spelare med tid, ändring och poäng
- Klona eller återställa matcher
- Avsluta matcher och visa resultat med vinnare eller oavgjort (draw)
- Dela matcher via QR-kod
- Spela i lag med lagläge och lagpoäng
- Spela kortspelen 41 och Leekha med egna regler
- Följa uppdateringar direkt via SignalR på alla enheter
- Spela som gäst, eller skapa ett konto och se alla sina matcher

---

## Funktioner

### Matchhantering

- Skapa match med valfritt spelnamn
- Sätta max antal spelare (med validering)
- Sätta målpoäng (Target score) som visas på matchen
- Låsa möjligheten att lägga till fler spelare
- Avsluta match
- Klona match (behåller spelare, inställningar och poäng)
- Reset match till ursprungsläge
- Resultat-popup med vinnare, oavgjort (draw) och fullständig placeringstabell
- QR-kodsdelning för att gå direkt till matchen
- Kopiera matchlänk
- En ruta frågar först när något viktigt försvinner: ta bort en match från listan, ta bort spelare, avsluta, Reset, ångra eller rensa en runda och radera kontot
- Senaste matcherna visas på startsidan (sparas bara i webbläsaren)

### Konton och gäster

- Gäster kan göra allt i en match utan att logga in
- Konto med e-post och lösenord; andra ser bara användarnamnet
- "Add me" när en match skapas, "Join as ..." i en match och "That's me" vid ett namn som redan finns
- Matcher kopplas aldrig automatiskt efter namn
- My Matches visar alla kopplade matcher med poäng och resultat, på alla enheter
- En match kan tas bort ur My Matches. Den är kvar för de andra, och en skyddad match blir öppen för ändringar
- Kontosidan visar hur mycket plats matcherna tar
- Klonade och återställda matcher behåller kopplingen
- Den som är inloggad kan skapa en skyddad match som bara hen kan ändra. Andra med länken kan följa den live. Raderas kontot blir matchen öppen för ändringar igen
- Glömt lösenord via e-post, byta lösenord och radera kontot. Ett bytt lösenord loggar ut de andra enheterna direkt
- När ett konto raderas försvinner e-posten, inloggningen och kopplingarna till matcherna. Själva matcherna och spelarnas namn är kvar för de andra
- Nya konton kan vara öppna, kräva inbjudningskod eller vara stängda (styrs från App Admin)

### Spellägen

- **Vanligt läge:** välj om högst eller lägst poäng vinner, med valfri målpoäng
- **41-läge** (väljs under Game): kräver exakt 4 spelare och spelas i rundor med bud. Bud 2, 3 och 4 ger samma poäng, 5 = 10, 6 = 12, 7 = 14, 8 = 16 och 9 = 27; ett missat bud ger minus lika mycket. Buden måste bli minst 11 tillsammans. Ett lag vinner när en spelare når 41 och partnern har mer än 0
- **Leekha-läge** (väljs under Game): kräver exakt 4 spelare som räknar poäng var för sig (spader dam = 13, ruter tio = 10, varje hjärter = 1). Appen kontrollerar att varje runda blir 36 poäng; den som når 101 förlorar. En mätare visar hur nära 101 varje spelare är, även med rundans nya poäng, och blir orange från 75 och röd vid 101

I 41- och Leekha-läget låses antalet spelare automatiskt till 4 och lag är påslaget från början. En hel runda sparas och ångras på en gång, alla rundor visas i en tabell, och appen säger till när matchen är avgjord. Under **Edit players** ändrar man namn, lag och poäng för hand.

Reglerna för varje spelläge finns under **Rules** på matchsidan, vid New match och på About.

### Lagläge

- Slå på lag ("Enable teams") direkt i matchvyn
- Placera spelare i lag
- Varje lag visar sina medlemmar och lagets totala poäng
- I vanligt läge vinner laget med bäst total poäng
- I Leekha-läget förlorar hela laget när en spelare når 101
- Ändringar synkas i realtid till alla klienter

### Spelare

- Lägg till spelare
- Ta bort spelare (med bekräftelsedialog)
- Ta bort spelare direkt i Create Game-vyn
- Byt namn (uppdateras även i poänghistoriken)
- Kontroll av duplicerade namn
- Max Players-validering — kan inte sänkas under antal tillagda spelare

### Gränser

- Högst 500 nya matcher per dag för varje konto. Gäster räknas per IP-adress. Reset och Clone räknas också
- Högst 600 ändringar i matcher per minut från samma IP-adress
- Räkningen börjar om när servern startas om
- Högst 50 MB per konto och 5 GB för hela appen. Gränserna ändras i App Admin. En match räknas för alla som har den i My Matches. När det är fullt går det att läsa, ångra, avsluta och ta bort, men inte spara mer. Storleken är beräknad och mäts högst en gång per minut när poäng sparas, så gränsen kan passeras lite
- Matcher där ingen med konto är med, och som inte är skyddade, tas bort efter 90 dagar utan nya poäng. Det sker en gång per dygn

### Poängsystem

- Öka poäng (+1, +5)
- Minska poäng (-1, -5)
- Anpassad poängändring (ange valfritt antal)
- Ångra den senaste poängändringen
- Optimistisk UI-uppdatering — poängen visas direkt, återställs vid fel
- Realtidsuppdatering

### Poänghistorik

- Alla poängändringar sparas i databasen (ScoreEntry)
- Historik visas grupperad per spelare med tid, ändring och poäng (före → efter)
- Uppdateras i realtid via SignalR
- Historik rensas automatiskt när spelare tas bort
- Namnbyte uppdateras i historiken

### Gränssnitt

- Tema: System (följer enheten), Light eller Dark. Inloggade väljer på kontosidan, gäster i menyn
- Responsiv design (mobil, tablet, desktop)
- Kan installeras som app på mobil och dator
- Global loading spinner vid alla HTTP-anrop
- Korta statusmeddelanden längst ner på skärmen
- Stora poängknappar som är lätta att träffa på mobilen
- Kortbilder från [Vector Playing Cards](https://github.com/notpeter/Vector-Playing-Cards) av Byron Knoll (fria att använda, public domain)
- Ikoner från [Lucide](https://lucide.dev) (ISC-licens)

### Realtid (SignalR)

- ScoreChanged
- ScoreHistoryEntry
- ScoreUndone
- PlayerAdded
- PlayerRemoved
- PlayerRenamed
- ScoreHistoryRenamed
- PlayerHistoryRemoved
- MatchFinished
- MatchReset
- PlayerTeamChanged
- TwoTeamModeChanged
- PlayerLinksChanged

---

## Arkitektur

Projektet är uppdelat i tre huvuddelar:

### Backend

- ASP.NET Core Minimal API
- SignalR Hub
- Entity Framework Core
- MatchStore
- ASP.NET Core Identity med inloggning i en HttpOnly-cookie
- SQLite (development)
- PostgreSQL (production / Docker)
- SQL Server (production / Azure)

### Frontend

- Blazor WebAssembly
- SignalR
- Responsiv UI
- Sidebar navigation
- Realtidsuppdatering
- QR-kodsgenerering via QRCoder

### Shared

- Delade modeller (GameMatch, GamePlayer, ScoreEntry)
- DTOs (Data Transfer Objects)
- Gemensamma regler och kontrakt
- Säkerställer att backend och frontend använder samma datastruktur

---

### API Endpoints

#### Match

- `GET /api/match/{id}` → Hämta match
- `POST /api/match` → Skapa match
- `POST /api/match/{id}/reset` → Reset match
- `POST /api/match/{id}/clone` → Klona match
- `POST /api/match/{id}/finish` → Avsluta match
- `GET /api/match/{id}/history` → Hämta poänghistorik
- `POST /api/match/{id}/history/{entryId}/undo` → Ångra en spelares senaste poängändring
- `GET /api/match/{id}/rounds` → Hämta rundorna i 41 och Leekha
- `POST /api/match/{id}/rounds` → Spara en runda
- `POST /api/match/{id}/rounds/{number}/undo` → Ångra den senaste rundan
- `POST /api/match/{id}/teams` → Slå på eller av lagläge

---

#### Spelare

- `POST /api/match/{id}/player` → Lägg till spelare
- `PUT /api/match/{id}/player/{playerId}/score` → Uppdatera poäng
- `PUT /api/match/{id}/player/{playerId}/name` → Byt namn
- `PUT /api/match/{id}/player/{playerId}/team` → Byt lag för spelare
- `DELETE /api/match/{id}/player/{playerId}` → Ta bort spelare

---

#### Konton

- `GET /api/account` → Vem som är inloggad
- `GET /api/account/registration` → Om nya konton kräver kod eller är stängda
- `POST /api/account/register` → Skapa konto
- `POST /api/account/login` → Logga in
- `POST /api/account/logout` → Logga ut
- `POST /api/account/forgot` → Skicka länk för nytt lösenord
- `POST /api/account/reset` → Välj nytt lösenord med länken
- `POST /api/account/password` → Byt lösenord
- `POST /api/account/delete` → Radera kontot
- `GET /api/account/matches` → Mina matcher
- `DELETE /api/account/matches/{id}` → Ta bort en match ur Mina matcher
- `GET /api/account/storage` → Hur mycket plats matcherna tar
- `GET /api/match/{id}/links` → Vilken spelare som är jag
- `POST /api/match/{id}/join` → Gå med i matchen
- `POST /api/match/{id}/player/{playerId}/claim` → Koppla en spelare till mitt konto
- `DELETE /api/match/{id}/claim` → Ta bort kopplingen

---

#### App Admin

Finns bara när `ADMIN_API_KEY` är satt, och bara på port `8090`. Varje anrop måste ha headern `Authorization: Bearer <ADMIN_API_KEY>`.

- `GET /admin/v1/status` → Hämta inställningar och användning
- `PATCH /admin/v1/settings` → Ändra inställningar
- `GET /admin/v1/invites` → Hämta inbjudningskoder
- `POST /admin/v1/invites` → Skapa inbjudningskod
- `DELETE /admin/v1/invites/{id}` → Ta bort inbjudningskod
- `GET /admin/v1/accounts` → Hämta konton
- `DELETE /admin/v1/accounts/{id}` → Ta bort konto

---

### SignalR Hub

Endpoint: /matchevents

---

## Projektstruktur

```text
Score-Counter/
├─ Dockerfile
├─ deploy.ps1              bygger och deployar till Azure
├─ .dockerignore
├─ .gitignore
├─ LICENSE
├─ README.md
├─ Backend/
│  ├─ Backend.csproj
│  ├─ Program.cs
│  ├─ appsettings.json
│  ├─ appsettings.Development.json
│  ├─ Admin/                admin-delen för App Admin
│  ├─ Database/             databaskontext, tabeller och start av databasen
│  ├─ Hubs/                 SignalR
│  ├─ Properties/
│  ├─ Routes/               API:ts adresser
│  └─ Services/             matcher, konton, lagring och mejl
├─ Frontend/
│  ├─ Frontend.csproj
│  ├─ Program.cs
│  ├─ App.razor
│  ├─ _Imports.razor
│  ├─ Components/           delar som sidorna använder
│  ├─ Layout/               sidans ram och meny
│  ├─ Pages/                sidorna
│  ├─ Properties/
│  ├─ Services/
│  └─ wwwroot/              startfil, CSS, ikoner och kortbilder
├─ Shared/                  modeller, DTO:er och regler för båda delarna
├─ Tests/                   tester
└─ Images/                  skärmbilder
```

---

## Flöde i systemet

- Skapa match
- Lägg till spelare
- Anslut klienter via SignalR
- Uppdatera poäng
- Realtidsuppdatering till alla klienter
- Poänghistorik sparas och synkas
- Avsluta eller reset match

## Så här kör du programmet

```
cd Backend
dotnet run
```

## Tester

```
dotnet test Tests
```

Testerna använder en egen tillfällig databas.

## Konfiguration

- Lokal databas (development):
  `Data Source=scorecounter.db`
- Produktion med PostgreSQL:
  - Används när miljövariabeln `DATABASE_URL` finns
  - Format: `postgres://user:lösenord@host:5432/databas` (även `?sslmode=require` fungerar)
  - Specialtecken i lösenordet måste URL-kodas, t.ex. `@` som `%40`
- Produktion med Azure (när `DATABASE_URL` saknas):
  - Azure SQL Server
  - Azure Key Vault (hemlighet: `SqlScoreCounterConnectionString`)

- Konton i produktion:

  | Inställning | Beskrivning |
  | --- | --- |
  | `PublicUrl` | Appens adress, för länken i mejlet. Utan den går det inte att återställa lösenord |
  | `Smtp__UserName` och `Smtp__Password` | Kontot som skickar mejl. För Gmail: adressen och ett applösenord |
  | `Smtp__Host`, `Smtp__Port`, `Smtp__From` | Behövs bara för andra än Gmail |
  | `ClientIpHeader` | Headern där en proxy skickar besökarens IP-adress, till exempel `CF-Connecting-IP`. Utan den delar alla på gränserna för inloggningsförsök, nya matcher och ändringar |
  | `ADMIN_API_KEY` | Valfritt, nyckeln för App Admin (minst 32 tecken). Utan den är admin-delen avstängd |

  Med `ADMIN_API_KEY` startar en admin-del på port `8090`. Där kan App Admin se antal konton och matcher, se och begränsa lagringen, öppna eller stänga för nya konton och skapa inbjudningskoder som fungerar en gång i 7 dagar. App Admin kan också se varje kontos e-post, lagring och när det skapades, men aldrig lösenord eller matcher, och ta bort konton. Då loggas personen ut direkt på alla enheter. Porten får aldrig öppnas mot internet.

  Inloggning kräver https i produktion (localhost går också bra). Utan SMTP skrivs länken i loggen under utveckling.
- Nya tabeller läggs till automatiskt i en databas som redan finns. Nya kolumner i gamla tabeller gör det inte.

## Köra med Docker och PostgreSQL

Docker-imagen innehåller både Backend och Frontend. Appen lyssnar på port 8080, och tabellerna skapas automatiskt i en tom databas vid första starten.

```bash
docker network create scorecounter
docker run -d --name scorecounter-db --network scorecounter -e POSTGRES_PASSWORD=byt-mig -e POSTGRES_DB=scorecounter -v scorecounter-data:/var/lib/postgresql/data postgres:17-alpine

docker build -t scorecounter .
docker run -d --name scorecounter --network scorecounter -p 8080:8080 -e DATABASE_URL=postgres://postgres:byt-mig@scorecounter-db:5432/scorecounter scorecounter
```

Öppna sedan http://localhost:8080.

## Publicering till Azure Portal

Programmet är förberett för att hostas på Microsoft Azure. Följ dessa steg för att sätta upp allt via Azure Portal:

1. **Skapa en Azure SQL-databas**
   - Gå till Azure Portal och skapa en SQL Database och en SQL Server.
   - Spara anslutningssträngen (Connection String) för databasen.

2. **Skapa en Azure Key Vault**
   - Skapa en Key Vault i samma resource group.
   - Lägg till en hemlighet (Secret) med namnet `SqlScoreCounterConnectionString` och klistra in anslutningssträngen från din SQL-databas.

3. **Skapa en App Service för backend**
   - Skapa en App Service.
   - Publicera backend-projektet till denna App Service (t.ex. via GitHub Actions eller ZIP deploy).

4. **Aktivera Managed Identity för App Service**
   - Gå till App Service > Identity > System assigned > Sätt till "On" och spara.

5. **Ge Key Vault access till App Service**
   - Gå till Key Vault > Access control (IAM) > Lägg till rolltilldelning.
   - Välj rollen "Key Vault Secrets User" och välj din App Service som principal.

### Deploya med skript

```powershell
.\deploy.ps1
```

Skriptet bygger både Frontend och Backend, publicerar och deployar via ZIP.

---

## Tekniker

- ASP.NET Core
- Blazor WebAssembly
- SignalR
- Entity Framework Core
- SQLite / PostgreSQL / SQL Server
- Docker
- Azure
- QRCoder

---

## English Summary

ScoreCounter is a real-time app for keeping score in games. You create a match, add players and change their scores, and every connected device sees the changes at once through SignalR. A match can be shared with a link or a QR code. The user interface is in English.

The app supports ordinary games where the highest or lowest score wins, team play, and the card games 41 and Leekha with their own rules. Guests can play without an account. With an account you can see all your matches on every device and create protected matches that only you can change.

The backend is built with ASP.NET Core Minimal APIs, SignalR and Entity Framework Core, and the frontend with Blazor WebAssembly. Data is stored in SQLite during development and in PostgreSQL or Azure SQL in production. The app can run with Docker or on Azure App Service.

---

## Utvecklare

- Alaa Alsous
- Astrid Skoglund
- Andreas Fransson
- Daniel Viklund
