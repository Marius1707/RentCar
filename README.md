# RentCar

Platformă de închiriere auto pentru mai multe firme partenere din Republica Moldova: căutare și rezervare online, prețuri dinamice, plăți și garanții, contracte semnate electronic, inspecții cu daune, întreținerea flotei, notificări (e-mail, SMS, în aplicație), rapoarte și dashboard. Backend-ul e un **monolit modular** în .NET 10 (ASP.NET Core Web API, EF Core, PostgreSQL), construit în jurul a 15 patternuri de proiectare. Frontend-ul (`frontend/`, React + TypeScript) are câte o interfață pentru fiecare rol: portalul clientului, operatorul firmei (tabletă / desktop), mecanicul (tabletă / telefon) și administratorul platformei.

- Cerințele: [`docs/specificatii.md`](docs/specificatii.md)
- Arhitectura (module, comunicare, outbox, multi-tenant, securitate, GDPR): [`docs/arhitectura.md`](docs/arhitectura.md)
- Patternurile (problemă, clase, fișiere, diagrame de clase): [`docs/patternuri.md`](docs/patternuri.md)
- Stadiul și limitările cunoscute: [`docs/progres.md`](docs/progres.md)

## Arhitectura pe scurt

```
src/
  RentCar.Api/                    host: DI, pipeline HTTP (securitate, erori, rate limiting, CORS), Serilog, Scalar, /health,
                                  comenzile "migrate" și "seed" (Seeding/)
  BuildingBlocks/RentCar.Shared/  contracte între module, evenimente, outbox, Result / ProblemDetails, ICurrentUser, IClock,
                                  IFileStorage, TOTP, health checks
  Modules/RentCar.Modules.*/      Identity, Partners, Fleet, Pricing, Booking, Payments, Contracts, Inspections,
                                  Maintenance, Notifications, Reporting — fiecare cu Domain / Application / Infrastructure / Api
frontend/                         SPA React + TypeScript + Vite (client, operator, mecanic, admin; vezi frontend/README.md)
tests/
  RentCar.Tests/                  xUnit (unitare, pe servicii reale cu depozite în memorie)
  e2e/                            fluxuri cap-coadă PowerShell pe API + PostgreSQL reale
```

Fiecare modul are propriul `DbContext` și propria schemă PostgreSQL; modulele nu se referă între ele, ci comunică prin interfețe din `RentCar.Shared` și prin evenimente de integrare livrate de un **outbox** tranzacțional (at-least-once, sigur pentru mai multe instanțe cu `FOR UPDATE SKIP LOCKED`). Multi-tenant: fiecare firmă vede doar datele ei (proxy-uri de protecție peste servicii).

## Cerințe

- [.NET SDK 10](https://dotnet.microsoft.com/) (pe mașina de dezvoltare SDK-ul e în `%USERPROFILE%\.dotnet`; comenzile de mai jos îl folosesc direct)
- PostgreSQL 16+ (utilizatorul are nevoie de drept de `CREATE EXTENSION` pentru `btree_gist`, folosit de constrângerea anti-suprapunere a rezervărilor)
- Opțional: `dotnet-ef` (`dotnet tool install -g dotnet-ef --version 10.*`) pentru a crea migrări noi
- Pentru fluxurile e2e: Windows PowerShell 5.1 și `psql`
- Pentru frontend: Node.js 20.19+ (testat cu 24) și npm

## Pornire

### 1. Secretele (User Secrets — niciun secret în repo)

```powershell
cd D:\Project\RentCar
$dotnet = "$env:USERPROFILE\.dotnet\dotnet.exe"
& $dotnet user-secrets set "ConnectionStrings:RentCar" "Host=localhost;Port=5432;Database=rentcar;Username=postgres;Password=<parola>" --project src/RentCar.Api
& $dotnet user-secrets set "Identity:Jwt:SigningKey" "<minim 32 de octeți aleatori, ex. openssl rand -base64 48>" --project src/RentCar.Api
& $dotnet user-secrets set "Identity:Seed:AdminPassword" "<parola admin-ului de Development>" --project src/RentCar.Api
# opțional: secretul TOTP (Base32) al admin-ului de Development — necesar fluxurilor e2e; fără el, admin-ul își configurează 2FA la prima autentificare
& $dotnet user-secrets set "Identity:Seed:AdminTotpSecret" "<secret Base32, ex. 32 de caractere A-Z2-7>" --project src/RentCar.Api
```

Fără `Identity:Jwt:SigningKey` aplicația nu pornește (validare la start). `dotnet user-secrets list --project src/RentCar.Api` arată ce e setat.

### 2. Migrările

```powershell
& $dotnet run --project src/RentCar.Api -- migrate      # aplică migrările tuturor celor 11 module și iese
```

(echivalent, per modul: `dotnet-ef database update --project src/Modules/RentCar.Modules.<Modul> --startup-project src/RentCar.Api --context <Modul>DbContext`).

### 3. Datele demo (Development)

```powershell
& $dotnet run --project src/RentCar.Api -- seed         # ~2 minute
```

Seed-ul aplică migrările, apoi simulează **trei luni de activitate prin serviciile reale ale modulelor**, cu ceasul mutat la momentul fiecărui pas (validări, prețuri, contracte, facturi și rapoarte sunt „de atunci”). Rezultatul:

- 3 firme cu locații în Chișinău, Bălți și Cahul; 30 de vehicule în toate clasele, cu RCA / ITP / CASCO (câteva expiră în curând, o vinietă e expirată);
- tarife, politici de preț (trepte de durată, weekend, B2B, fidelitate, șofer tânăr), sezoane, extra-uri, coduri promo (`BINEVENIT10`, `TOAMNA300`);
- personal pentru fiecare rol, ~40 de clienți cu niveluri de fidelitate Gold / Silver / Bronze, un cont B2B cu doi șoferi;
- ~500 de rezervări în toate stările (încheiate, active, confirmate, de confirmat, anulate, respinse, neprezentări, expirate), cu contracte semnate (OTP + semnătură desenată), prelungiri, inspecții cu daune și cazuri de daună, o daună constatată după închidere, revizii și reparații încheiate, două mașini în service acum, facturi (închiriere, taxe, penalizări, B2B lunar), notificări și modelul de citire al rapoartelor.

Seed-ul refuză să ruleze dacă găsește deja datele demo. Ca să-l reiei: `powershell -ExecutionPolicy Bypass -File tests\e2e\Clear-DemoData.ps1`, apoi din nou `seed`. E-mailurile și SMS-urile istoricului ajung în `src/RentCar.Api/App_Data/mail-demo` și `sms-demo` (ignorate de git).

### 4. Rularea

```powershell
& $dotnet run --project src/RentCar.Api                 # http://localhost:5144
```

- Documentația API (Scalar): <http://localhost:5144/scalar> — `POST /api/identity/auth/login`, apoi pasul de 2FA, copiază `accessToken` în butonul Bearer.
- Health: <http://localhost:5144/health> (bază de date + migrări, outbox, joburi) și `/health/live`.
- Notificări în timp real: hub SignalR `/hubs/notifications` (tokenul în `access_token`).

### 5. Frontend-ul

```powershell
cd frontend
npm install
npm run dev                                             # http://localhost:5173 (API-ul trebuie să ruleze pe :5144)
```

Vite trimite `/api`, `/hubs` (SignalR), `/health` și `/scalar` către API, deci în Development nu e nevoie de CORS. Fiecare rol are interfața lui (conturile mai jos):

- **Client** (`maria.popa@demo.rentcar.md` / `Demo!Rent2026`): căutare, rezervare și plată cu card de test, contract cu OTP (în Development codul apare în `src/RentCar.Api/App_Data/mail`), inspecții, facturi, profil.
- **Operator** (`operator.autorent@…`, 2FA la prima autentificare): panoul firmei, rezervări cu undo și audit, predarea și returnarea mașinii, clienți, flotă, prețuri, plăți, locații și contract, rapoarte — sub `/staff`.
- **Mecanic** (`mecanic.autorent@…`): agenda inspecțiilor, formularul de inspecție pe tabletă, estimarea cazurilor de daună, lucrările pas cu pas, revizii și ateliere.
- **Admin** (`admin@rentcar.local`): panoul platformei, firme (și „lucrează ca această firmă”), utilizatori (2FA, deblocare, lista neagră), planuri și ateliere, rapoarte globale, sistem (notificări, outbox, joburi, audit, GDPR, setări).
 După o schimbare de contract în backend: `npm run api:generate` (cu API-ul pornit) regenerează clientul TypeScript. Detalii în [`frontend/README.md`](frontend/README.md).

## Conturi demo (doar Development)

Toate conturile create de seed au parola **`Demo!Rent2026`** (domeniul `demo.rentcar.md`). Conturile Admin și Operator au **2FA obligatoriu**: la prima autentificare, răspunsul conține `twoFactorSetupRequired`, `twoFactorSetup.secret` și `twoFactorSetup.otpAuthUri` — adaugă secretul în Google Authenticator (sau alt autentificator TOTP), apoi trimite primul cod la `POST /api/identity/auth/login/2fa/setup` împreună cu `twoFactorToken`. Răspunsul conține tokenurile și 8 coduri de recuperare. Autentificările următoare: parola, apoi codul la `/login/2fa`.

| Rol | Cont | Observații |
|---|---|---|
| Admin (platformă) | `admin@rentcar.local` | parola din `Identity:Seed:AdminPassword`; 2FA cu `Identity:Seed:AdminTotpSecret` (dacă e setat) |
| Admin (demo) | `admin@demo.rentcar.md` | 2FA configurat la prima autentificare |
| Operator — AutoRent Demo (Chișinău) | `operator.autorent@demo.rentcar.md`, `operator2.autorent@demo.rentcar.md` | 2FA obligatoriu |
| Operator — Nord Car Demo (Bălți) | `operator.nordcar@demo.rentcar.md` | 2FA obligatoriu |
| Operator — Sud Drive Demo (Cahul) | `operator.suddrive@demo.rentcar.md` | 2FA obligatoriu |
| Mecanic | `mecanic.autorent@demo.rentcar.md`, `mecanic.nordcar@…`, `mecanic.suddrive@…` | fără 2FA (opțional) |
| Client VIP (Gold) | `victor.rusu@demo.rentcar.md` | multe închirieri Premium |
| Clienți frecvenți (Gold) | `maria.popa@demo.rentcar.md`, `andrei.lungu@demo.rentcar.md` | |
| Client șofer tânăr | `olga.turcan@demo.rentcar.md` | 22 de ani: taxa de șofer tânăr apare automat în ofertă |
| Șoferi B2B (Agrologistic Demo SRL) | `vlad.ursu@demo.rentcar.md`, `diana.melnic@demo.rentcar.md` | plată prin transfer, factură lunară |
| Alți clienți | `prenume.nume@demo.rentcar.md` (ex. `cristina.moraru@…`, `gheorghe.cazacu@…`) | Silver / Bronze |

Carduri de test (gateway simulat): `4242424242424242` / `5555555555554444` aprobate, `4000000000000002` refuzat, `4000000000009995` fonduri insuficiente, `4000000000000069` expirat. Codurile OTP de semnare se văd în `App_Data/mail` / `App_Data/sms` (Development).

## Teste

```powershell
& $dotnet build RentCar.sln
& $dotnet test RentCar.sln                              # xUnit
cd frontend; npm test; npm run build                    # Vitest + build-ul frontend-ului
```

Verificarea în browser (playwright-core pe Edge / Chrome instalat; API + `npm run dev` pornite, date demo din `seed`): `npm run e2e:client`, `e2e:operator`, `e2e:mechanic`, `e2e:admin` din `frontend/` — detalii în [`frontend/README.md`](frontend/README.md). Scripturile schimbă datele demo; `Clear-DemoData.ps1` + `seed` le refac.

Fluxurile cap-coadă (pornesc singure API-ul, curăță datele `E2E Rent …` / `…@e2e.md` la început și la final; au nevoie de User Secrets, inclusiv `Identity:Seed:AdminTotpSecret`):

```powershell
powershell -ExecutionPolicy Bypass -File tests\e2e\Contracts.Flow.ps1
powershell -ExecutionPolicy Bypass -File tests\e2e\Inspections.Flow.ps1
powershell -ExecutionPolicy Bypass -File tests\e2e\Maintenance.Flow.ps1
powershell -ExecutionPolicy Bypass -File tests\e2e\Notifications.Flow.ps1
powershell -ExecutionPolicy Bypass -File tests\e2e\Reporting.Flow.ps1
powershell -ExecutionPolicy Bypass -File tests\e2e\Security.Flow.ps1
```

Detalii în [`tests/e2e/README.md`](tests/e2e/README.md).

## Configurare (secțiunile din `appsettings.json`)

| Secțiune | Ce reglează |
|---|---|
| `Identity:Jwt`, `Identity:Security`, `Identity:Privacy`, `Identity:Loyalty` | tokenuri; blocare, 2FA (rolurile obligatorii); versiunile consimțămintelor, retenția pozelor actelor; fidelitate |
| `RateLimiting` | limitele `Auth`, `Otp`, `OtpPerIp`, `Public` (cereri / fereastră) |
| `Cors:AllowedOrigins`, `ForwardedHeaders:KnownProxies` / `KnownNetworks` | originile frontend-ului; proxy-urile de încredere (IP-ul real al clientului) |
| `Outbox` | intervalul de polling, lotul, numărul maxim de încercări |
| `Clock:TimeZone` | fusul orar al regulilor de calendar (implicit `Europe/Chisinau`) |
| `Payments`, `Contracts`, `Inspections`, `Maintenance`, `Notifications`, `Reporting` | regulile fiecărui modul (gateway, OTP, gravitatea daunelor, alerte, canale, raportul săptămânal …) |
| `DataProtection:KeysPath` | locul inelului de chei (secretele TOTP sunt criptate cu el); implicit `App_Data/keys` |

## Securitate și date personale

- JWT (15 min) + refresh rotit (7 zile); 2FA TOTP obligatoriu pentru Admin / Operator, opțional pentru ceilalți; blocare după 5 încercări eșuate; politică de parole; rate limiting; headere de securitate; CORS; ForwardedHeaders.
- GDPR / Legea nr. 133: consimțăminte versionate la înregistrare, export al datelor (`GET /api/identity/me/data-export`, ZIP), dreptul la ștergere (`POST /api/identity/me/erasure`: anonimizare în toate modulele prin eveniment, cu păstrarea documentelor financiare obligatorii), retenția automată a pozelor actelor de identitate.
- Secretele nu stau în repo: User Secrets în Development, variabile de mediu / vault în producție.
