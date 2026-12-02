# RentCar — arhitectura

RentCar e un **monolit modular**: un singur proces ASP.NET Core (.NET 10) și o singură bază PostgreSQL, împărțite în 11 module cu granițe stricte. Fiecare modul are straturile Domain → Application → Infrastructure → Api, propriul `DbContext` și **propria schemă** PostgreSQL. Modulele nu se referă între ele: comunică doar prin interfețe și evenimente definite în `RentCar.Shared`.

## 1. Modulele și dependențele de compilare

```mermaid
flowchart TB
    Api["RentCar.Api<br/>(host: DI, pipeline HTTP, Serilog, Scalar,<br/>rate limiting, CORS, /health, comenzile migrate / seed)"]
    Shared["RentCar.Shared<br/>(contracte între module, evenimente, outbox,<br/>Result, ICurrentUser, IClock, IFileStorage, TOTP, pipeline HTTP)"]

    subgraph Modules["Module (fiecare: Domain / Application / Infrastructure / Api + schemă proprie)"]
        Identity
        Partners
        Fleet
        Pricing
        Booking
        Payments
        Contracts
        Inspections
        Maintenance
        Notifications
        Reporting
    end

    Api --> Modules
    Api --> Shared
    Identity & Partners & Fleet & Pricing & Booking & Payments & Contracts & Inspections & Maintenance & Notifications & Reporting --> Shared
    Tests["RentCar.Tests (xUnit)"] --> Modules
```

Regula e verificată de graful de proiecte: un modul are `ProjectReference` doar spre `RentCar.Shared`. Tipurile interne ale unui modul sunt `internal`; public e doar ce folosește host-ul (interfețele de servicii pentru controllere, extensia `Add<Modul>Module`).

| Modul | Schema | Ce deține |
|---|---|---|
| Identity | `identity` | utilizatori, roluri, JWT + refresh, 2FA (TOTP), blocare, profil client, fidelitate, conturi B2B, consimțăminte, pozele actelor |
| Partners | `partners` | firme, locații (program), arborele firmă → locații → vehicule |
| Fleet | `fleet` | vehicule, documente (RCA, CASCO, ITP, vinietă), stările vehiculului |
| Pricing | `pricing` | tarife, politici, sezoane, extra-uri, coduri promo, calculul ofertei |
| Booking | `booking` | rezervări, validare, comenzi + undo + audit, predare / returnare |
| Payments | `payments` | plăți, garanții, rambursări, facturi (TVA, PDF, B2B lunar) |
| Contracts | `contracts` | contracte, acte adiționale, versiuni, semnare OTP + semnătură desenată |
| Inspections | `inspections` | inspecții, daune cu poze, cazuri de daună, PDF |
| Maintenance | `maintenance` | planuri, scadențe, ordine de lucru, ateliere, alerte |
| Notifications | `notifications` | jurnalul trimiterilor, inbox în aplicație, preferințe, canale e-mail / SMS / SignalR |
| Reporting | `reporting` | modelul de citire (proiecții), rapoarte, dashboard, raportul săptămânal |

## 2. Comunicarea între module

Două căi, ambele cu contractele în `RentCar.Shared/Contracts`:

1. **Apel sincron prin interfață publică** — când un modul are nevoie de un răspuns acum (ex. Booking întreabă Pricing prețul, Fleet disponibilitatea, Payments încasează). Interfața și DTO-urile stau în Shared; implementarea `internal` stă în modulul proprietar și e înregistrată în DI.
2. **Eveniment de integrare prin outbox** — când un modul anunță ce s-a întâmplat și alții reacționează (ex. rezervare confirmată → Contracts generează contractul, Fleet trece mașina în Reserved, Notifications anunță clientul, Reporting actualizează proiecțiile).

```mermaid
flowchart LR
    subgraph Sync["Apeluri sincrone (interfețe din Shared)"]
        direction LR
        B1[Booking] -- "IPriceQuoteProvider" --> P1[Pricing]
        B1 -- "IFleetDirectory" --> F1[Fleet]
        B1 -- "IPaymentService" --> Pay1[Payments]
        B1 -- "IRentalContractService" --> C1[Contracts]
        B1 -- "IInspectionService" --> I1[Inspections]
        M1[Maintenance] -- "IVehicleBookingsReassigner" --> B1
        Id1[Identity] -- "ICustomerBookingActivity" --> B1
        R1[Reporting] -- "I*ReportingSource (rebuild)" --> B1
    end
```

```mermaid
flowchart LR
    Booking -- "BookingConfirmed / StatusChanged / RentalCompleted / PenaltyCharged …" --> Bus(("outbox<br/>Booking"))
    Bus --> Contracts
    Bus --> Fleet
    Bus --> Payments
    Bus --> Identity
    Bus --> Notifications
    Bus --> Reporting
    Inspections -- "VehicleInspected / DamageCase* " --> Bus2(("outbox<br/>Inspections"))
    Bus2 --> Fleet
    Bus2 --> Maintenance
    Bus2 --> Payments
    Bus2 --> Notifications
    Bus2 --> Reporting
    Identity -- "CustomerErased (GDPR)" --> Bus3(("outbox<br/>Identity"))
    Bus3 --> Payments
    Bus3 --> Notifications
```

Contractele evenimentelor sunt în `Shared/Contracts/*IntegrationEvents.cs`, `NotificationEvents.cs`, `InspectionEvents.cs`, `MaintenanceContracts.cs`, `ReportingContracts.cs`, `PrivacyContracts.cs`. Câmpurile noi ale unui eveniment existent sunt **opționale** (cu valoare implicită), ca mesajele deja scrise în outbox să se poată citi în continuare.

## 3. Outbox: livrare garantată, at-least-once

```mermaid
sequenceDiagram
    autonumber
    participant API as Controller / serviciu
    participant Agg as Agregat (ex. Booking)
    participant Ctx as ModuleDbContext
    participant DB as PostgreSQL (schema modulului)
    participant Proc as OutboxProcessor (job per modul)
    participant H as Handlere (alte module)

    API->>Agg: Confirm()
    Agg-->>Agg: Raise(BookingConfirmedIntegrationEvent)
    API->>Ctx: SaveChangesAsync()
    Ctx->>DB: UPDATE bookings + INSERT outbox_messages (aceeași tranzacție)
    loop la fiecare Outbox:PollingIntervalSeconds (2 s)
        Proc->>DB: BEGIN; SELECT … FOR UPDATE SKIP LOCKED LIMIT 50
        Proc->>H: DispatchAsync(eveniment) — fiecare mesaj în scope-ul lui de DI
        alt reușit
            Proc->>DB: ProcessedOnUtc = acum
        else eșuat
            Proc->>DB: Attempts++, NextAttemptAtUtc = acum + 2^n s (max 5 min)
        end
        Proc->>DB: COMMIT (eliberează rândurile)
    end
```

- **Aceeași tranzacție** (`Shared/Infrastructure/ModuleDbContext.cs`): evenimentul nu se poate pierde și nici publica fără schimbare.
- **Mai multe instanțe** (`Shared/Outbox/OutboxProcessor.cs`, `EfOutboxStore`): lotul e citit cu `FOR UPDATE SKIP LOCKED` într-o tranzacție ținută până la salvare, deci două instanțe care citesc simultan nu livrează același mesaj de două ori — a doua sare peste rândurile blocate.
- **At-least-once**: dacă procesul cade după livrare și înainte de commit, mesajul se livrează din nou. De aceea **fiecare handler e idempotent** (index unic, „există deja?”, valori setate, nu adunate).
- **Dead-letter** după `Outbox:MaxAttempts` (10): mesajul rămâne în tabel cu `IsDeadLettered`, iar health check-ul `outbox` devine Degraded.
- `IOutboxDrainer.DrainAllAsync()` livrează imediat tot ce e scadent (folosit de comanda `seed`, care rulează fără joburi de fundal).

## 4. Multi-tenant (Proxy de protecție)

Fiecare firmă vede doar datele ei. Regula unică stă în `Shared/Auth/ICurrentUser.cs` (`CanAccessPartner`: Admin vede tot; Operator / Mechanic doar firma lor) și e aplicată în **proxy-uri** puse între controller și serviciu:

```mermaid
flowchart LR
    C[Controller<br/>[Authorize(Roles=…)]] --> P["TenantXServiceProxy<br/>(ICurrentUser)"]
    P -->|firma corectă| S[XService]
    P -->|altă firmă| N404[404 — nu dezvăluie existența]
    P -->|rol greșit| N403[403]
```

Proxy-urile: `TenantPartnerServiceProxy`, `TenantVehicleServiceProxy`, `TenantPricingAdminServiceProxy`, `TenantBookingOperatorServiceProxy`, `TenantPaymentOperatorServiceProxy`, `TenantContractServiceProxy`, `TenantInspectionApiProxy`, `TenantMaintenanceApiProxy`, `TenantReportingApiProxy`. Atributele `[Authorize(Roles = …)]` de pe controllere sunt a doua linie de apărare. Implementările contractelor dintre module (`IFleetDirectory` …) nu trec prin proxy: sunt apeluri de încredere, fără utilizator.

## 5. Pipeline-ul HTTP (host)

```mermaid
flowchart TB
    R[Cerere] --> FH[ForwardedHeaders<br/>IP-ul real în spatele proxy-ului de încredere]
    FH --> CID[CorrelationIdMiddleware<br/>X-Correlation-Id → log + ProblemDetails]
    CID --> EX[ExceptionHandler<br/>GlobalExceptionHandler → ProblemDetails]
    EX --> SH[SecurityHeadersMiddleware<br/>CSP, X-Frame-Options, nosniff …]
    SH --> HSTS[HSTS (în afara Development)]
    HSTS --> LOG[Serilog request logging<br/>CorrelationId, UserId]
    LOG --> CORS[CORS „frontend”]
    CORS --> AUTH[JWT Bearer]
    AUTH --> RL[RateLimiter<br/>auth / otp / public + OTP per IP]
    RL --> AZ[Authorization]
    AZ --> MVC["Controllere<br/>FluentValidationActionFilter (400 unitar)<br/>ProblemDetailsResultFilter"]
```

- **Erori**: erorile de business sunt `Result` / `Error` (`Shared/Results`), transformate de `ToProblem()` în ProblemDetails 400 / 401 / 403 / 404 / 409 / 422 / 429; excepțiile tehnice ajung la `GlobalExceptionHandler` (500 fără detalii în producție; 409 pentru conflicte de concurență). Toate primesc `type`, `instance` și `correlationId`.
- **Validare unitară**: orice argument de acțiune cu un `IValidator<T>` în DI e validat înainte de controller; erorile de model binding au aceeași formă (`ValidationProblemDetails`, `title: "Validation"`).
- **Health**: `/health` (bază de date + migrări la zi, outbox-urile tuturor modulelor, joburile de fundal după heartbeat) și `/health/live`.

## 6. Securitate

| Mecanism | Unde |
|---|---|
| JWT access (15 min) + refresh (7 zile) cu rotație și detectarea refolosirii | `Identity/Infrastructure/Security/JwtTokenService.cs`, `Domain/Users/User.cs` |
| 2FA TOTP (RFC 6238, Google Authenticator) — obligatoriu pentru Admin și Operator (configurare forțată la prima autentificare), opțional pentru client / mecanic; coduri de recuperare; protecție la refolosirea unui cod | `Shared/Security/Totp.cs`, `Identity/Application/AuthService.cs`, `AccountServices.cs`, `Infrastructure/Security/TwoFactorProtector.cs` (secretele criptate cu Data Protection) |
| Blocare după 5 încercări eșuate (parolă sau cod), 15 min | `User.RegisterFailedSignIn`, `Identity:Security` |
| Politică de parole (10+ caractere, majusculă, minusculă, cifră, simbol, nu una comună, nu numele din e-mail) | `Identity/Application/Validators.cs` |
| Rate limiting: `auth` și `public` per IP, `otp` per client + per IP | `RentCar.Api/Platform/PlatformServices.cs`, `RateLimiting:*` |
| ForwardedHeaders (doar de la proxy-urile din `ForwardedHeaders:KnownProxies` / `KnownNetworks`), CORS (`Cors:AllowedOrigins`), headere de securitate, HSTS | `PlatformServices.cs`, `Shared/Api/HttpPipeline.cs` |
| Niciun secret în repo (User Secrets / variabile de mediu) | `README.md` |

## 7. GDPR / Legea nr. 133

```mermaid
sequenceDiagram
    autonumber
    actor Client
    participant Id as Identity (PrivacyService)
    participant Bk as Booking (ICustomerBookingActivity)
    participant OB as outbox Identity
    participant Pay as Payments
    participant Ntf as Notifications

    Client->>Id: POST /api/identity/me/erasure
    Id->>Bk: rezervări deschise?
    alt da
        Id-->>Client: 409 Identity.Erasure.OpenBookings
    else nu
        Id->>Id: User.Anonymize() — e-mail, nume, telefon, IDNP, permis înlocuite; cont închis; pozele șterse; IP-urile din consimțăminte șterse
        Id->>OB: CustomerErasedIntegrationEvent (aceeași tranzacție)
        OB->>Pay: tokenurile de card uitate (plățile și facturile rămân — obligație fiscală)
        OB->>Ntf: inbox și preferințe șterse, jurnalul fără adresă și conținut
        Id-->>Client: 200 (data anonimizării)
    end
```

- **Consimțământ** la înregistrare (termeni și prelucrarea datelor obligatorii, marketing opțional), cu versiunea textului, data și IP-ul; istoric append-only, marketingul se poate retrage (`/api/identity/me/consents`).
- **Export** (`GET /api/identity/me/data-export`, sau Admin pentru orice client): ZIP cu câte un JSON per modul (`IPersonalDataExporter` în Identity, Booking, Payments, Contracts, Inspections, Notifications) + pozele actelor + `manifest.json`.
- **Retenție**: pozele actelor de identitate se șterg automat la `Identity:Privacy:DocumentPhotoRetentionMonths` (6) luni de la ultima închiriere (sau de la încărcare, fără închirieri), niciodată cât timp o rezervare e deschisă — job zilnic `DocumentRetentionBackgroundService` + `POST /api/identity/clients/documents/retention/run` (Admin).
- **Ce rămâne după ștergere**: facturile și plățile (Codul fiscal, Legea contabilității), contractele semnate (dovada acordului), rezervările (fără date personale, doar id-uri) — toate legate de un client anonim.

## 8. Timp, bani, fișiere

- „Acum” vine din `TimeProvider` / `IClock` (DI), niciodată din `DateTime.UtcNow` în aplicație — de aceea seed-ul poate simula trei luni mutând ceasul. În bază totul e UTC; regulile de calendar folosesc ora Chișinăului (`Clock:TimeZone`).
- Sumele: `decimal`, 2 zecimale, `MidpointRounding.AwayFromZero`, coloane `numeric(12,2)`.
- Fișierele (semnături, poze, PDF-uri atașate): `IFileStorage` (implicit disc local, `App_Data/files`), înlocuibil cu S3 / MinIO printr-o înregistrare.
