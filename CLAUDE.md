# RentCar

Platformă de închiriere auto construită ca **monolit modular** în .NET 10 (ASP.NET Core Web API cu controllere, EF Core + PostgreSQL).

## Specificația

**Sursa de adevăr pentru cerințe: [`docs/specificatii.md`](docs/specificatii.md).** Citește secțiunea relevantă înainte de a implementa un modul.

- **Patternuri**: respectă maparea celor 15 patternuri din **secțiunea 12** (pattern → modul → utilizare). Când implementezi o funcționalitate listată acolo, folosește patternul indicat, în modulul indicat. Patternurile „de rezervă” se folosesc doar dacă e nevoie explicită. Singleton este interzis.
- **Facturile (Billing) fac parte din modulul Payments** — nu crea un modul Billing separat.

## Progres

**Starea proiectului: [`docs/progres.md`](docs/progres.md)** — module terminate, unde e implementat fiecare pattern, stub-uri active, limitări cunoscute, pași următori. Citește-l înainte de a începe un modul nou.

**Regulă:** după fiecare modul (sau schimbare majoră) actualizează `docs/progres.md`: data și modulul din antet, tabelul de module, starea patternurilor (cu căi), stub-urile înlocuite sau adăugate, limitările noi sau rezolvate, pașii următori și numărul de teste.

## Structură

```
RentCar.sln
Directory.Build.props          # net10.0, Nullable, ImplicitUsings — comune tuturor proiectelor
src/
  RentCar.Api/                 # Host: compoziție DI, pipeline HTTP, Serilog, Scalar (OpenAPI)
  BuildingBlocks/
    RentCar.Shared/            # Contracte comune: interfețe publice ale modulelor, evenimente, abstracții
  Modules/
    RentCar.Modules.<Nume>/    # Identity, Partners, Fleet, Booking, Pricing, Payments,
      Domain/                  # Contracts, Inspections, Maintenance, Notifications, Reporting
      Application/
      Infrastructure/
      Api/
tests/
  RentCar.Tests/               # xUnit
  e2e/                         # scripturi cap-coadă (PowerShell) pe API + PostgreSQL reale
frontend/                      # SPA React + TypeScript + Vite (în afara soluției .NET) — vezi frontend/README.md
```

## Frontend (`frontend/`)

- Stack: React 19, TypeScript 5.9 (nu 7: `openapi-typescript` are nevoie de API-ul JS al compilatorului), Vite 8, Mantine 9 (atenție la API-ul nou: `Grid gap`, `Collapse expanded`, valorile din `@mantine/dates` sunt șiruri locale `YYYY-MM-DD HH:mm:ss`), TanStack Query, React Router 8, react-hook-form + zod 4, i18next, @microsoft/signalr.
- **Clientul API e generat din OpenAPI:** după orice schimbare de contract în backend rulează `npm run api:generate` (API-ul pornit) și commit-uiește `openapi/rentcar.json` + `src/api/schema.ts`. Pe controllere declară tipul răspunsului (`[ProducesResponseType<T>]`), altfel clientul nu are tipuri. Enum-urile sunt șiruri și numerele `number` în document (`ConfigureHttpJsonOptions`, `StrictNumberSchemaTransformer`).
- Apelurile trec prin `useApi()` → `unwrap(api.client.GET(...))`; erorile sunt `ApiError` (ProblemDetails). Pe pagini se afișează cu `ErrorAlert`, la acțiuni cu `useNotifyError()`; erorile de validare merg pe câmpuri cu `applyServerErrors`. Datele de la API sunt UTC: pentru afișare folosește `lib/format.ts`, pentru pickere `localToUtcIso` / `utcToLocal`.
- Fără stare la nivel de modul (aceeași regulă ca „fără Singleton”): sesiunea, clientul API, i18n și QueryClient se creează în `main.tsx` și se dau prin provideri (testele își creează propriile instanțe; vezi `src/test/render.tsx`).
- Textele UI: cheie nouă în `src/i18n/ro.ts`, apoi în `ru.ts` / `en.ts` (tipizate după ro). Testul `i18n.test.ts` verifică toate cheile `t('…')` și etichetele enum-urilor din OpenAPI.
- Endpoint-urile publice ale marketplace-ului stau sub `/api/catalog/*`, fiecare în modulul proprietar (locații — Partners, vehicul — Fleet, extra-uri — Pricing).
- Paginile personalului stau în `src/features/operator/` (rute sub `/staff`, `RequireRole` Operator / Admin); operatorul lucrează pe firma contului (`useOperatorPartner`). Acțiunile cu efect folosesc `ConfirmAction` (dialog, motiv opțional); wizard-urile își calculează progresul din starea serverului (`handoverChecks` / `returnChecks`), nu din state local. Paginile mecanicului stau în `src/features/mechanic/` (rute deschise Mechanic / Operator / Admin, gândite pentru tabletă și telefon: butoane mari, poze din cameră); editorul de inspecție `operator/InspectionEditor.tsx` e comun ambelor interfețe; pașii lucrării vin din server (`stepViews`). Paginile adminului stau în `src/features/admin/`; adminul alege în antet firma pe care lucrează, iar `api/partnerScope.ts` o adaugă la apelurile de listă (un endpoint de listă nou folosit de paginile de personal se trece în `PARTNER_SCOPED_PATHS`; paginile globale folosesc `allPartners`).
- Comenzi: `npm run dev` (proxy către `:5144`), `npm test`, `npm run build`, `npm run lint`, `npm run e2e:client` / `e2e:operator` / `e2e:mechanic` / `e2e:admin` (verificare în browser, playwright-core pe Edge / Chrome instalat, API + Vite pornite, date demo; vezi `frontend/README.md`).

Fiecare modul are straturile:
- **Domain** – entități, value objects, reguli de domeniu. Fără dependențe de EF/ASP.NET.
- **Application** – cazuri de utilizare, validare (FluentValidation), interfețe pentru infrastructură.
- **Infrastructure** – `DbContext`-ul modulului, configurări EF, migrații, implementări.
- **Api** – controllere / endpoint-uri ale modulului și extensia de înregistrare în DI.

## Graful de referințe (obligatoriu)

- Modul → `RentCar.Shared` (și NIMIC altceva din soluție).
- `RentCar.Api` → toate modulele + `RentCar.Shared`.
- `RentCar.Tests` → toate modulele.
- **Modulele NU se referă între ele.** Nu adăuga niciodată `ProjectReference` de la un modul la altul.

## Reguli de arhitectură

1. **Fără Singleton-uri manuale.** Nu folosi pattern-ul Singleton (`static Instance`, clase statice cu stare, câmpuri statice mutabile). Toate dependențele se obțin prin **Dependency Injection** (constructor injection). Durata de viață (`AddScoped`/`AddTransient`/`AddSingleton`) se decide doar la înregistrarea în container.
2. **Fiecare modul are propriul `DbContext` și propria schemă PostgreSQL** (ex. `modelBuilder.HasDefaultSchema("fleet")`). Un modul nu accesează tabelele altui modul și nu partajează `DbContext`. Migrațiile sunt per modul.
3. **Comunicarea între module** se face doar:
   - prin **interfețe publice definite în `RentCar.Shared`** (implementate de modulul proprietar și înregistrate în DI), sau
   - prin **evenimente** (contractele evenimentelor stau în `RentCar.Shared`).
   Niciun modul nu folosește tipuri interne ale altui modul.
4. Fiecare modul expune o singură metodă de extensie de înregistrare (ex. `AddFleetModule(IConfiguration)`) apelată din `RentCar.Api/Program.cs`.
5. Tipurile interne ale modulului sunt `internal` unde e posibil; public doar ce e necesar pentru host.
6. Proprietățile comune (`TargetFramework`, `Nullable`, `ImplicitUsings`) stau doar în `Directory.Build.props` — nu le duplica în `.csproj`.

## Building blocks (`RentCar.Shared`)

- `Domain/BaseEntity` (Id Guid v7, `CreatedAt`, `UpdatedAt`) și `Domain/AggregateRoot` (colectează domain events).
- `Events/IDomainEvent`, `IDomainEventHandler<T>`, `IDomainEventDispatcher` — dispatcher propriu, **fără MediatR**. Handlerele se înregistrează scoped în DI.
- `Infrastructure/ModuleDbContext` — bază pentru DbContext-urile modulelor: completează `CreatedAt`/`UpdatedAt`; evenimentele **`IIntegrationEvent`** (care pleacă din modul) sunt scrise în tabelul `outbox_messages` al modulului **în aceeași tranzacție** cu agregatul; celelalte domain events sunt trimise in-process după commit. Modulele implementează `ConfigureModel(ModelBuilder)` (nu `OnModelCreating`), ca tabelul de outbox să fie adăugat automat.
- `Outbox/` — `OutboxProcessor` + `AddOutbox<TContext>()` (un BackgroundService per modul): livrare **at-least-once** cu reîncercări (backoff exponențial, dead-letter după `Outbox:MaxAttempts`). **Handlerele de evenimente de integrare trebuie să fie idempotente** (ex. index unic pe BookingId, verificare „există deja?").
- `Time/IClock` — „acum" și fusul orar al platformei (`Clock:TimeZone`, implicit `Europe/Chisinau`). În baza de date totul e UTC; regulile de calendar (weekend, sezon, luna facturii, „azi", vârsta șoferului, valabilitatea RCA / ITP) folosesc ora locală prin `IClock`.
- `Results/Result`, `Result<T>`, `Error` (`Validation`/`NotFound`/`Conflict`/`Failure`) — erorile de business se returnează, nu se aruncă. `Api/ResultHttpExtensions.ToProblem()` le transformă în ProblemDetails (400/404/409/422).
- `Modules/IModule` + `AddModule<T>()` / `MapModules()`; `AddSharedKernel()` înregistrează dispatcher-ul, `TimeProvider` și `ICurrentUser`.
- `Auth/ICurrentUser` (UserId, Role, PartnerId) — singura sursă pentru utilizatorul curent în module; nu citi claim-uri direct. `CanAccessPartner(partnerId)` = regula multi-tenant (Admin vede tot; Operator/Mechanic doar firma lor). `Roles` are constantele pentru `[Authorize(Roles = ...)]` (`Staff`, `AdminOrOperator` etc.).
- `Contracts/` — interfețele publice dintre module (modulele care le folosesc au `global using RentCar.Shared.Contracts;`):
  - `IPartnerDirectory` (Partners), `IFleetDirectory` (Fleet), `ICustomerDirectory` (Identity), `IPriceQuoteProvider` (Pricing);
  - `IPaymentService` (implementat de Payments; cererea conține metoda: Card / Cash / BankTransfer), `IRentalContractService` (implementat de Contracts; Booking doar citește starea contractului), `IInspectionService` (implementat de Inspections), `IBookingDirectory` și `IVehicleBookingsReassigner` (implementate de Booking), `IMaintenanceInspectionService` (Inspections), `IRevenueDirectory` (Payments), `IStaffDirectory` (Identity), `IDocumentSigningService` (implementat de Contracts: OTP + semnătură desenată pentru documentele altor module, ex. raportul de inspecție), `IUserContactDirectory` (Identity: e-mail, telefon, limbă) și `INotificationSender` (implementat de Notifications: mesaj direct pe un canal, logat, cu reîncercări; `Topic` + `IdempotencyKey`). Nu mai există stub-uri; o implementare nouă înlocuiește doar înregistrarea din `<Modul>Module.cs`;
  - evenimente de integrare (`BookingIntegrationEvents.cs`, `InspectionEvents.cs`, prin outbox): Fleet (starea vehiculului, kilometrajul), Payments (facturi), Identity (puncte de fidelitate), Contracts, Inspections le tratează cu `IDomainEventHandler<T>`;
  - conținutul semnat (contracte, rapoarte de inspecție) se hash-uiește cu `Hashing/CanonicalJson` (SHA-256 pe JSON canonic);
  - pentru Reporting: evenimentele `VehicleDetailsChanged` / `VehicleStatusChanged` (Fleet), `PaymentSettled` / `RefundSettled` (Payments), `DamageCaseClosed` (Inspections) și sursele de snapshot `I*ReportingSource` (`ReportingContracts.cs`); liniile de extra poartă tipul în `Code` (`PriceQuoteLine` → `BookingLine`);
  - `ICustomerDirectory` dă și nivelul de fidelitate și contul B2B (`IsCorporate`, `CorporateAccountId`), pe care Pricing le folosește;
  - vocabularul comun: `VehicleClass`, `FuelType`, `Transmission`, `ExtraType`, `LoyaltyTier`, `CustomerVerificationStatus`. Un modul nou expune date altor module tot așa: interfață + DTO în Shared, implementare `internal` în modulul proprietar.
- `Validation/ValidateToErrorAsync()` — transformă un rezultat FluentValidation în `Error.Validation`.
- `Files/IFileStorage` — stocare de fișiere (implicit `LocalDiskFileStorage`, `FileStorage:RootPath` = `App_Data/files`, ignorat de git); se înlocuiește cu S3 / MinIO printr-o înregistrare. `Time/ClockExtensions.LocalDate(utc)` — data locală pentru reguli de calendar (vârstă, valabilitatea documentelor).

## Convenții în module (exemplu de referință: Fleet)

- Fiecare modul are o clasă `<Nume>Module : IModule` și extensia `Add<Nume>Module(IConfiguration)`.
- Connection string comun: `ConnectionStrings:RentCar`; fiecare DbContext folosește `HasDefaultSchema("<modul>")` și `MigrationsHistoryTable("__EFMigrationsHistory", "<modul>")`.
- Id-urile se generează în cod → în configurările EF folosește `ValueGeneratedNever()` pentru chei.
- Enum-urile se salvează ca string; în JSON sunt string (`JsonStringEnumConverter`).
- Domeniul primește timpul ca parametru (`DateTime utcNow`); în Application folosește `TimeProvider` din DI, nu `DateTime.UtcNow`.
- Validarea input-ului: FluentValidation în Application; regulile de domeniu: în entități/stări, prin `Result`.
- Referințele către alte module sunt doar prin Id (ex. `Vehicle.PartnerId`, `CurrentLocationId`), fără FK între scheme.
- **Multi-tenant (Proxy)**: serviciile cu date per firmă se înregistrează ca `IXService → TenantXServiceProxy(XService, ICurrentUser)`; controllerele primesc doar interfața. Proxy-ul returnează 404 pentru datele altei firme (nu dezvăluie existența) și 403 pentru rolul greșit. Implementările din `Contracts/` (folosite între module) NU trec prin proxy.
- Autorizare: `[Authorize(Roles = ...)]` pe controllere/acțiuni + verificarea din proxy (apărare în adâncime).
- **Booking folosește namespace-ul `RentCar.Modules.Bookings`** (plural, `RootNamespace` în csproj), ca agregatul `Booking` să nu se ciocnească cu namespace-ul modulului. Proiectul/assembly-ul rămâne `RentCar.Modules.Booking`.
- Intervalele de închiriere în Booking sunt **UTC** (`DateTime` cu `Kind = Utc`, JSON cu `Z`); validatorul respinge altceva.
- Suprapunerile de rezervări sunt garantate de constrângerea PostgreSQL `ex_bookings_vehicle_no_overlap` (`EXCLUDE USING gist`, `tstzrange(PickupAt, BlockedUntil)`, scrisă manual în migrarea `InitialBooking`, cu extensia `btree_gist`); `BookingRepository` traduce `23P01` în `Booking.VehicleNotAvailable`. Verificarea din lanțul de validare e doar pentru mesaje clare.
- Handlerele din Chain of Responsibility sunt înregistrate **Transient** — fiecare lanț (complet / doar vehicul) își leagă propriile instanțe; ordinea se schimbă în `BookingModule.cs`.
- Sume de bani: `decimal`, rotunjite la 2 zecimale cu `MidpointRounding.AwayFromZero` (`Pricing.Domain.Calculation.Money`); fiecare linie din breakdown e rotunjită, iar totalurile sunt suma liniilor. Coloane: `HasPrecision(12, 2)`.
- După `migrations add`, rulează `dotnet build RentCar.sln` înainte de `database update --no-build` — altfel `dotnet-ef` folosește DLL-ul vechi din `bin` al Api și nu vede migrarea nouă.
- Migrații: `dotnet-ef migrations add <Nume> --project src/Modules/RentCar.Modules.<Modul> --startup-project src/RentCar.Api --context <Modul>DbContext --output-dir Infrastructure/Persistence/Migrations`.

## Pachete NuGet

- Module: `Microsoft.EntityFrameworkCore` 10.0.x, `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.x, `FluentValidation`.
- Api: `Microsoft.EntityFrameworkCore.Design` 10.0.x, `Serilog.AspNetCore`, `Scalar.AspNetCore`.
- Rămâi pe linia **10.0.x** pentru EF Core / Npgsql (versiunile 11.x țintesc net11.0 și nu sunt compatibile).

## Comenzi

**Niciun secret nu stă în appsettings sau în repo** — toate sunt în User Secrets (proiectul `RentCar.Api`), citite atât de aplicație, cât și de `dotnet-ef`. Nu scrie parole, chei sau connection string-uri cu parolă în fișiere din repo (inclusiv în acest fișier și în `docs/`). Pe o mașină nouă:

```
dotnet user-secrets set "ConnectionStrings:RentCar" "Host=localhost;Port=5432;Database=rentcar;Username=postgres;Password=<parola>" --project src/RentCar.Api
dotnet user-secrets set "Identity:Jwt:SigningKey" "<minim 32 de octeți aleatori, ex. openssl rand -base64 48>" --project src/RentCar.Api
dotnet user-secrets set "Identity:Seed:AdminPassword" "<parola admin-ului de Development>" --project src/RentCar.Api
dotnet user-secrets set "Identity:Seed:AdminTotpSecret" "<secret TOTP Base32 al admin-ului>" --project src/RentCar.Api   # opțional; necesar fluxurilor e2e
```

Fără `Identity:Jwt:SigningKey` aplicația nu pornește (validare la start). Fără `Identity:Seed:AdminPassword` admin-ul nu se creează (avertisment în log). Admin și Operator au **2FA TOTP obligatoriu**: fără `AdminTotpSecret`, admin-ul își configurează 2FA la prima autentificare. Vezi ce e setat cu `dotnet user-secrets list --project src/RentCar.Api`.

Pe această mașină SDK-ul .NET 10 este în `%USERPROFILE%\.dotnet` (cel din PATH, `C:\Program Files\dotnet`, are doar 8.0):

```
~/.dotnet/dotnet.exe build RentCar.sln
~/.dotnet/dotnet.exe test RentCar.sln
~/.dotnet/dotnet.exe run --project src/RentCar.Api     # Scalar UI: http://localhost:5144/scalar, health: /health
~/.dotnet/dotnet.exe run --project src/RentCar.Api -- migrate   # aplică migrările tuturor modulelor și iese
~/.dotnet/dotnet.exe run --project src/RentCar.Api -- seed      # date demo (doar Development); reluare: tests\e2e\Clear-DemoData.ps1
powershell -ExecutionPolicy Bypass -File tests\e2e\Contracts.Flow.ps1   # cap-coadă: pornește API-ul, rulează fluxul, curăță datele
```

Fluxurile cap-coadă: `Contracts`, `Inspections`, `Maintenance`, `Notifications`, `Reporting`, `Security` (`*.Flow.ps1`). Se loghează cu 2FA prin `Connect-E2EStaff` / `Connect-E2EAdmin` din `E2E.Common.ps1` și nu ating datele demo (firmele `… Demo SRL`). Un script nou care trimite ceva adminilor sau atinge tabele noi extinde `Clear-E2EData`.

**Testele cap-coadă stau toate în `tests/e2e/`** (vezi `tests/e2e/README.md`): dot-source `E2E.Common.ps1`, apelează `Clear-E2EData` la început (scriptul trebuie să poată fi rulat de mai multe ori), marchează datele cu `E2E Rent …` / `@e2e.md`, extinde `Clear-E2EData` pentru tabele noi, fără secrete în scripturi și doar caractere ASCII (Windows PowerShell 5.1 citește greșit UTF-8 fără BOM).

## Stadiu

- **Fleet**: vehicule, documente, State (stările vehiculului), Proxy multi-tenant, `IFleetDirectory`.
- **Identity**: utilizatori + roluri, JWT (access 15 min + refresh 7 zile, rotație cu detectarea refolosirii), profil client (verificare documente, blacklist), seed Admin în Development.
- **Partners**: firme + locații (program în `jsonb`), Composite (Firmă → Locații → Vehicule), Proxy multi-tenant, `IPartnerDirectory`.
- **Pricing**: tarife (clasă sau vehicul, + garanție), politică per firmă (trepte de durată, weekend, B2B, fidelitate, vârstă șofer tânăr), sezoane, coduri promo, catalog de extra-uri; Strategy (`Domain/Calculation/Strategies`), Decorator (`Domain/Calculation/Components`), `POST /api/pricing/quote` public, configurare prin proxy multi-tenant.
- **Booking**: rezervări cu State (`Domain/States`), Chain of Responsibility la creare (`Application/Validation`), Command + invoker + undo + jurnal de audit (`Application/Commands`), Facade `RentalFacade` (predare / returnare), politică per firmă (blocare 15 min, tampon 2 h, neprezentare, anulare, eligibilitate, taxe după returnare), job de fundal pentru expirarea blocărilor, „rezervă din nou la fel" (Prototype: `Booking.CloneForRebooking`).
- **Payments** (schema `payments`): plăți, garanții (Held → Captured → Released), rambursări, facturi cu TVA (`Payments:Vat`) numerotate per firmă și an (`PREFIX-2026-000123`), PDF cu QuestPDF, factură lunară B2B (job + `POST /api/payments/operator/b2b-invoices`). Abstract Factory (`Application/Methods`: familiile Card / Cash / BankTransfer), Adapter (`Application/Gateways/IPaymentGateway` + `Infrastructure/Gateways/Maib|Stripe`, gateway activ din `Payments:Gateway`, totul simulat), Builder (`Domain/Invoicing/InvoiceBuilder` + `InvoiceDirector`).
  - Carduri de test: `4242424242424242` / `5555555555554444` aprobate, `4000000000000002` refuzat, `4000000000009995` fonduri insuficiente, `4000000000000069` expirat.
- **Identity**: în plus, fidelitate (1 punct / 10 MDL la Booking Completed; Bronze / Silver ≥1000 / Gold ≥3000, `Identity:Loyalty`) și conturi B2B (`/api/identity/corporate-accounts`: modificări Admin, citire și Operator).
- **Contracts** (schema `contracts`): contract Draft generat la `BookingConfirmed` (outbox), numerotat per firmă și an (`CTR-2026-000001`), șablon de condiții per firmă cu placeholder-e (`{{CustomerName}}` …), contract B2B pe baza contractului-cadru. Builder (`Domain/Building`: `RentalContractBuilder`, `AddendumBuilder`, `ContractDirector`), Memento (`Domain/Versioning`: `ContractMemento`, caretaker `ContractHistory`, `ContractComparer`; originator `RentalContract.CreateMemento` / `Amend`). Semnare: OTP 6 cifre (`Contracts:Otp`, 10 min, 3 încercări, max 3 coduri / 10 min per contract → 429 `ErrorType.RateLimited`) prin `INotificationSender` + semnătură desenată (PNG prin `IFileStorage`), cu oră, IP, user agent și SHA-256 al conținutului (`ContractContentHasher`). PDF QuestPDF, trimis pe e-mail la semnare. `RentalFacade.StartRental` cere contract `Signed` fără acte adiționale nesemnate și plata cash confirmată.
- **Inspections** (schema `inspections`): inspecții la predare / returnare / mentenanță, cu Factory Method (`Domain/Creation/InspectionCreators.cs`: `InspectionCreator.CreateInspection()` → `PickupInspection` / `ReturnInspection` / `MaintenanceInspection`, TPH, checklist propriu), Composite (`Domain/Tree/InspectionNodes.cs`: vehicul → zone → componente → daune, `IInspectionNode`) și Visitor (`Domain/Tree/InspectionVisitors.cs`: cost estimat din `DamageRateCard` per firmă, daune noi față de predare, datele PDF-ului). Daune cu poze (`IFileStorage`); la returnare, fiecare daună nouă deschide un `DamageCase` (Open → Estimated de mecanic → Approved de operator → Charged / Waived; FullInsurance → clientul plătește 0). `FinishRental` e refuzat (`Inspections.DamageCasesPending`) până se decid toate cazurile; o daună cu gravitatea ≥ `Inspections:SevereDamageSeverity` (4) duce vehiculul în Damaged. Confirmarea clientului prin `IDocumentSigningService` (Contracts). Fără inspecție detaliată, `RentalFacade` primește una rapidă din citirile ei.
- **Notifications** (schema `notifications`): Observer — subiectul `Application/Observers/NotificationEventPublisher.cs` (`Subscribe` / `Unsubscribe`), alimentat de `Application/Translation/IntegrationEventTranslator.cs` (evenimentele din outbox-urile celorlalte module, contracte în `Shared/Contracts/NotificationEvents.cs`) și de jobul de reamintiri (`Application/Jobs/ReminderService.cs`: 24 h / 2 h înainte de ridicare, întârziere la returnare); observatorii `Client` / `Operator` / `Mechanic` / `AdminNotificationObserver` (`NotificationObservers.cs`) vin din DI și aleg destinatarii (operatorii firmei după `PartnerId`). Adapter — `Application/Channels/INotificationChannel.cs` (intern) cu `InAppChannel` (DB + SignalR, hub `/hubs/notifications`, grupuri `user:{id}` / `partner:{id}`, token în `access_token`), `EmailChannel` (MailKit; `Notifications:Email:Mode` = `Pickup` → `.eml` în `App_Data/mail`, sau `Smtp`), `FakeOrangeSmsAdapter` / `FakeMoldcellSmsAdapter` (`Notifications:Sms:Provider`; fișiere în `App_Data/sms`; numerele terminate în 0000 eșuează temporar, în 9999 sunt respinse). Șabloane ro / ru / en în `Domain/Templates.cs` (limba din `User.PreferredLanguage`), subiectele și canalele implicite în `Domain/Topics.cs`; preferințe per utilizator (OTP, întârzierea și alertele critice nu se pot dezactiva). `NotificationLog`: o intrare per canal și destinatar, cheie de idempotență unică (eveniment + subiect + destinatar + canal), reîncercări cu backoff (`Notifications:Retry`), retrimitere de Admin; corpul OTP se șterge după livrare. Maintenance nu mai trimite alerte: publică `MaintenanceAlertIntegrationEvent`; un document reînnoit (`VehicleDocumentAddedIntegrationEvent` din Fleet) eliberează imediat mașina.
- **Maintenance** (schema `maintenance`): planuri (vehicul / model / clasă / flotă, sarcini „X km SAU Y luni”), scadențe (`Domain/MaintenancePlan.cs`: `DueCalculator`), ordine de lucru cu Template Method (`Application/Processes/WorkOrderProcess.cs`: `ExecuteAsync()` nevirtuală, pașii Open → ScheduleWorkshop → Diagnose → ReserveParts → PerformWork → QualityCheck → Close; subclase `ScheduledServiceWorkOrder`, `RepairWorkOrder`, `TireChangeWorkOrder`, `DamageRepairWorkOrder`; reluabilă — se oprește la pasul care așteaptă), ateliere externe, Mediator (`Application/Mediation/MaintenanceMediator.cs`: Fleet InService / Available prin `ServiceHold` + outbox, reasignarea rezervărilor prin `IVehicleBookingsReassigner`, notificarea clientului fără alternativă). Controlul de calitate e o inspecție de mentenanță (`IMaintenanceInspectionService`). Job de alerte (`AlertService`, `POST /api/maintenance/alerts/run`): revizii scadente, documente în 30 / 7 / 1 zile, RCA / ITP expirat → mașina indisponibilă până la reînnoire. Cost / venit per vehicul (`IRevenueDirectory`). Caz de daună aprobat → ordin DamageRepair automat; o daună găsită după închidere (`/api/inspections/{id}/late-damages`) e facturată separat (`InvoiceType.LateDamage`).
- **Reporting** (schema `reporting`): model de citire propriu din evenimentele de integrare ale celorlalte module (`Application/Projections/ReportingProjector.cs`, handlere idempotente — rândurile au cheia proprietarului, evenimentele setează valori) + reconstruire din datele existente (`ProjectionRebuilder`, prin `I*ReportingSource` din `Shared/Contracts/ReportingContracts.cs`, implementate `internal` în modulele proprietare; `POST /api/reporting/projections/rebuild`, Admin). Bridge (`Application/Reports/ReportGenerator.cs`: abstracția `Report` × implementorul `IReportExporter` — `Infrastructure/Export/ReportExporters.cs`: PDF / XLSX (ClosedXML) / CSV / JSON; `ReportFactory`), Template Method (`ReportGenerator<TData>.GenerateAsync` sealed: ValidateParameters → CollectData → Aggregate → BuildReportModel → Export; rapoartele din `Reports.cs` suprascriu doar `CollectDataAsync` și `Aggregate`), Proxy cu cache (`Application/Dashboard/Dashboard.cs`: `CachingReportProxy` peste `DashboardService`, invalidat prin versiunile din `IReportCacheInvalidator`), în spatele proxy-ului multi-tenant `TenantReportingApiProxy`. Raport săptămânal luni de la 07:00 local pe e-mail cu PDF (`WeeklyReportService`). Un eveniment nou de raportat = handler în `ReportingProjector` + înregistrare în `ReportingModule.cs`; un format nou = un `IReportExporter`; un raport nou = o subclasă de `ReportGenerator<TData>` + un caz în `ReportFactory`.

- **Securitate și GDPR** (Identity + platformă): 2FA TOTP (`Shared/Security/Totp.cs`; obligatoriu pentru Admin / Operator cu configurare forțată la primul login — răspunsul de login are `twoFactorRequired` / `twoFactorSetupRequired` + `twoFactorToken`, pașii `/api/identity/auth/login/2fa` și `/login/2fa/setup`; opțional pentru client / mecanic; coduri de recuperare; secretul criptat cu Data Protection), blocare după 5 eșecuri (`Identity:Security`), politică de parole, rate limiting (`Shared/Api/RateLimitPolicies.cs`: `auth`, `otp`, `public`; `RateLimiting:*`), CORS (`Cors:AllowedOrigins`), `ForwardedHeaders` doar de la proxy-urile de încredere, headere de securitate. GDPR: consimțăminte versionate, export ZIP (`IPersonalDataExporter` în fiecare modul cu date de client), ștergere = anonimizare + `CustomerErasedIntegrationEvent` (refuzată cu o rezervare deschisă, prin `ICustomerBookingActivity`), retenția pozelor actelor (`Identity:Privacy`). Contractele în `Shared/Contracts/PrivacyContracts.cs`.
- **Platformă**: pipeline HTTP comun în `Shared/Api/HttpPipeline.cs` (correlation id `X-Correlation-Id`, headere, `GlobalExceptionHandler`, ProblemDetails îmbogățit, eroarea de validare unificată prin `FluentValidationActionFilter`); compoziția în `RentCar.Api/Platform/PlatformServices.cs` (`AddPlatform` / `UsePlatform` / `MapHealth`); `/health` (bază de date + migrări, outbox, joburi prin `IJobMonitor` — orice `BackgroundService` nou raportează cu `jobs.Beat(...)`) și `/health/live`; outbox cu `FOR UPDATE SKIP LOCKED`. Comenzile `migrate` și `seed` (`RentCar.Api/Seeding/`: date demo prin serviciile reale, ceas mutat pe trei luni, doar Development; conturile demo și parola lor în `README.md`).

Development: admin `admin@rentcar.local` (din `appsettings.Development.json`); parola e în User Secrets (`Identity:Seed:AdminPassword`), iar 2FA cu `Identity:Seed:AdminTotpSecret`. În Scalar: login → pasul 2FA (`/login/2fa` cu `twoFactorToken` și codul) → copiază `accessToken` → butonul de autentificare Bearer.

- **Frontend — pasul 1 din 4** (`frontend/`): fundația (client API generat, JWT + refresh, ProblemDetails, i18n ro / ru / en, temă luminoasă / întunecată, layout per rol) și portalul clientului: căutare, configurator cu ofertă live, plată cu cronometrul blocării, rezervările mele (anulare cu penalizarea afișată, prelungire, rezervă din nou), contract cu OTP, inspecții cu schița mașinii, facturi, profil (documente, fidelitate, notificări, 2FA, export / ștergere), notificări SignalR. 
- **Frontend — pasul 2 din 4** (`frontend/src/features/operator/`): interfața operatorului — panoul firmei (KPI-uri, grafice Recharts, liste de azi / mâine, alerte), rezervări (căutare, filtre, acțiuni cu confirmare, undo, audit), wizard-urile de predare (contract OTP + semnătură desenată, cash, inspecție, start) și returnare (inspecție cu poze, daune noi, taxe calculate de `return-preview`, aprobarea cazurilor, finalizare), clienți și B2B, flotă (documente, poze, istoric, costuri), prețuri, plăți și facturi, locații și șablonul contractului, rapoarte. 
- **Frontend — pasul 3 din 4** (`frontend/src/features/mechanic/`): interfața mecanicului — panoul zilei, agenda inspecțiilor (`GET /api/inspections/agenda`), formularul de inspecție tactil (citiri, checklist, schița pe zone → componentă → daună cu poze, daunele de la predare marcate), cazurile de daună (poze predare / returnare alăturate, cost sugerat, estimare piese + manoperă), lucrările cu stepper-ul Template Method și acțiunile fiecărui pas, scadențe / istoric / ateliere. Seed-ul demo are planuri de mentenanță și ateliere.
- **Frontend — pasul 4 din 4** (`frontend/src/features/admin/`): interfața adminului — panoul global, firme (cu „lucrează ca această firmă”), utilizatori (dezactivare, deblocare, resetarea 2FA, lista neagră), conturi B2B, planuri și ateliere editabile, rapoarte globale (raport săptămânal, rebuild), sistem (notificări, outbox, joburi, audit, GDPR, consimțăminte și setări). Backend: administrarea utilizatorilor și jurnalele adminului în Identity (`IdentityAdmin.cs`), `Shared/Api/AdminAuditFilter` (orice modificare făcută de un Admin ajunge în jurnal, fără secrete, prin `IAdminAuditLog`), monitorul outbox în `IOutboxRegistration` + `RentCar.Api/Platform/AdminSystemController.cs`, auditul global al rezervărilor (`GET /api/booking/operator/audit`).

**Starea: proiectul e complet — backend (11 module, 15 patternuri, 6 fluxuri e2e PowerShell) și frontend (client, operator, mecanic, admin; 4 scripturi de verificare în browser)** — vezi `docs/progres.md` §5.
