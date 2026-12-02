# RentCar — frontend

SPA în React 19 + TypeScript + Vite, în afara soluției .NET. Toți cei patru pași sunt făcuți: fundația și **portalul clientului**, apoi, sub `/staff`, **interfața operatorului**, **interfața mecanicului** și **interfața adminului platformei**.

## Pornire

```
# 1. backend (din rădăcina repo-ului): PostgreSQL pornit, User Secrets setate, date demo opționale
~/.dotnet/dotnet.exe run --project src/RentCar.Api            # http://localhost:5144

# 2. frontend
cd frontend
npm install
npm run dev                                                    # http://localhost:5173
```

În Development, browserul vorbește doar cu Vite. Vite trimite mai departe `/api`, `/hubs` (WebSocket SignalR), `/health`, `/scalar` și `/openapi` către `http://localhost:5144` (altă adresă: `API_URL=http://host:port npm run dev`), deci CORS nu intervine. Dacă frontend-ul e servit separat (`npm run build` → `dist/`), setează `VITE_API_URL` la adresa API-ului și adaugă originea frontend-ului în `Cors:AllowedOrigins` al backend-ului. Pentru Development sunt deja trecute `http://localhost:5173` și `:4200`.

Conturi demo (după `dotnet run --project src/RentCar.Api -- seed`): de ex. clientul `maria.popa@demo.rentcar.md`, parola `Demo!Rent2026` (vezi `README.md` din rădăcină). Operatorii demo (`operator.autorent@demo.rentcar.md` …) au 2FA obligatoriu: la prima autentificare scanezi QR-ul cu o aplicație de autentificare. Mecanicii demo (`mecanic.autorent@demo.rentcar.md` …) intră doar cu parola; 2FA e opțional (din profil). Adminul de Development e `admin@rentcar.local` (parola și secretul TOTP în User Secrets).

## Scripturi

| Script | Ce face |
|---|---|
| `npm run dev` | server de dezvoltare cu proxy către API |
| `npm run build` | verificare TypeScript (`tsc -b`) + build de producție în `dist/` |
| `npm test` | testele Vitest + Testing Library (o singură rulare); `npm run test:watch` în mod watch |
| `npm run lint` | oxlint |
| `npm run e2e:client` / `e2e:operator` / `e2e:mechanic` / `e2e:admin` | verificarea în browser pe datele demo (vezi „Verificarea în browser”) |
| `npm run api:generate` | descarcă `openapi/v1.json` de la API-ul pornit în `openapi/rentcar.json` (copie salvată în repo, ca build-ul să nu depindă de backend) și regenerează tipurile `src/api/schema.ts` cu openapi-typescript. Se rulează după orice schimbare de contract în backend |

## Stack și alegeri

- **Mantine 9** ca set de componente, în loc de shadcn/ui. Are tot ce cere aplicația fără Tailwind și fără componente copiate în repo: AppShell pentru layout-urile per rol, temă luminoasă / întunecată cu `localStorageColorSchemeManager`, selectoare de dată și oră (`@mantine/dates`), notificări, modale, Stepper, Timeline, PinInput pentru coduri OTP / 2FA și EmptyState.
- **openapi-typescript + openapi-fetch**: tipuri generate din documentul OpenAPI și un client `fetch` mic, tipizat pe rută. Fără cod generat de întreținut, spre deosebire de orval. Backend-ul descrie numerele ca `number` (`StrictNumberSchemaTransformer`) și enum-urile ca șiruri, cu valorile lor (`ConfigureHttpJsonOptions` + `JsonStringEnumConverter`).
- **TanStack Query** pentru datele de pe server, **React Router 8** (rute încărcate la cerere), **react-hook-form + zod** pentru formulare, **i18next** (ro implicit, ru, en), **@microsoft/signalr** pentru notificări în timp real și **qrcode.react** pentru QR-ul 2FA. **Recharts** pentru graficele panoului operatorului (chunk separat, încărcat doar cu paginile personalului).
- **TypeScript 5.9**, nu 7: `openapi-typescript` folosește API-ul JavaScript al compilatorului, pe care TypeScript 7 (nativ) nu îl mai are.

## Structură

```
src/
  api/          http.ts (createApi: JWT, refresh automat, retry după 401, download), errors.ts (ApiError din ProblemDetails),
                schema.ts (generat), types.ts (alias-uri), ApiProvider
  auth/         SessionStore (tokenuri în memorie + localStorage), AuthProvider (login în doi pași), RequireRole
  i18n/         ro.ts (sursa), ru.ts / en.ts (tipizate după ro: o cheie lipsă = eroare de compilare)
  layouts/      ClientLayout (antet, meniu lateral pe mobil), StaffLayout (AppShell cu bară laterală)
  components/   feedback (ErrorAlert cu correlation id, PageLoader, Empty), OtpDialog, CarSketch, PriceBreakdown,
                HoldCountdown, VehicleImage (ilustrație per clasă când mașina nu are poze), insigne de stare
  features/     search, booking (configurator, plată, rezervările mele, detaliu + anulare / prelungire / rezervă din nou),
                contracts, inspections, invoices, profile, notifications (clopoțel + SignalR), auth, staff,
                operator (panou, rezervări + acțiuni + undo + audit, wizard-uri de predare / returnare, clienți și B2B,
                flotă, prețuri, plăți, locații și șablonul contractului, rapoarte; editorul de inspecție tactil comun),
                mechanic (panou, agenda și pagina inspecției, cazuri de daună cu estimare, lucrări cu stepper, revizii și ateliere),
                admin (panou global, firme, utilizatori și lista neagră, sistem: notificări, outbox, joburi, audit, GDPR, setări)
  main.tsx      rădăcina de compoziție: SessionStore, createApi, i18n, QueryClient, router (fără stare la nivel de modul)
```

## Interfața operatorului (`/staff`)

Pentru Operator (firma lui) și Admin; bara laterală din `StaffLayout`, paginile se încarcă la cerere.

- **Panou**: ridicări / returnări azi și mâine, de confirmat, întârzieri, plăți cash / transfer și rambursări de confirmat, cazuri de daună deschise, documente care expiră; KPI-uri și grafice Recharts; se reîmprospătează la evenimentele SignalR ale firmei (`partnerEvent`).
- **Rezervări**: tabel cu căutare (rezervare, client, telefon, nr. înmatriculare) și filtre în URL; detaliu cu acțiunile (Confirmă, Respinge, Prelungește, Anulează, Neprezentare, Reasignează), fiecare cu dialog de confirmare (`ConfirmAction`), **Undo** pentru ultima acțiune anulabilă și jurnalul de audit.
- **Wizard-ul de predare** (`HandoverWizard`): client → contract (OTP trimis clientului, semnătură desenată pe canvas — `SignaturePad`) → plată și garanție → inspecția de predare → start. **Wizard-ul de returnare** (`ReturnWizard`): inspecția (schița pe zone, poze din camera telefonului / tabletei, comprimate) → daune noi → taxe calculate de server → aprobarea cazurilor de daună → finalizare. Fiecare pas arată „Gata / Lipsește” din starea serverului, deci un reload nu pierde progresul.
- **Clienți** (verificarea actelor cu poze, istoric, fidelitate, B2B), **Flota** (vehicule, documente, poze, istoricul stărilor, costuri), **Prețuri** (tarife, reduceri, sezoane, coduri promo, extra-uri, tarifele de daune, politica rezervărilor), **Plăți și facturi** (confirmări, facturi, lunara B2B), **Locații și contract** (program, editorul șablonului cu placeholder-e și previzualizare), **Rapoarte** (vizualizare + PDF / Excel / CSV).

## Interfața mecanicului (`/staff`)

Pentru Mechanic (firma lui); rutele se deschid și operatorului / adminului. Gândită întâi pentru tabletă și telefon: butoane mari, rânduri întregi apăsabile, puțin text de introdus, poze direct din cameră.

- **Panou**: inspecțiile de azi (start / continuare dintr-o atingere), cazurile de estimat, lucrările mele cu pasul curent, reviziile scadente, mașinile în service.
- **Inspecții**: agenda unei zile (`/staff/inspections?date=YYYY-MM-DD`: ridicări, returnări — și cele întârziate —, controale de calitate), ale mele, în lucru. **Editorul de inspecție** (`operator/InspectionEditor.tsx`, același și în wizard-urile operatorului): kilometraj, combustibil / baterie cu butoane rapide, curățenie, checklist-ul tipului cu butoane mari și „restul sunt în regulă”, schița pe zone → componentele zonei → formularul daunei (tip, gravitate 1–5, descriere opțională, poze), la returnare daunele de la predare marcate „încă prezentă”.
- **Cazuri de daună**: pozele de la predare și de la returnare alăturate, costul sugerat (din tariful firmei), estimarea pe piese + manoperă cu nota pentru operator.
- **Lucrări**: ale mele / atelierul / închise, lucrare nouă (și din scadențe, cu sarcina planului), detaliul cu stepper-ul pașilor Template Method (făcut / sărit / curent cu „așteaptă …”), panoul pasului curent (atribuire, diagnostic, piese, manoperă, inspecția de control) și „Continuă”; un control de calitate picat arată neconformitățile și redeschide lucrul.
- **Revizii și ateliere**: scadențe (km și timp), istoricul și costurile unui vehicul, ateliere externe, planuri.

## Interfața adminului (`/staff`)

Pentru Admin. Bara laterală are trei grupuri: **platformă** (panou global, firme, utilizatori, sistem), **operare** (paginile operatorului) și **atelier** (paginile mecanicului). În antet, adminul alege **firma pe care lucrează** („Toate firmele” sau una): `api/partnerScope.ts` adaugă firma la apelurile de listă ale paginilor de personal (lista explicită de endpoint-uri, cu numele exact al parametrului), iar proxy-urile multi-tenant din backend o respectă. Alegerea stă în `SessionStore` (din `main.tsx`) și se citește cu `useStaffPartner()`; paginile globale cer toate firmele cu `allPartners`. Un endpoint de listă nou folosit de paginile de personal se adaugă în `PARTNER_SCOPED_PATHS`.

- **Panou global**: KPI-urile platformei, alertele (`/health`, outbox, documente, revizii), grafice comparative și indicatorii fiecărei firme.
- **Firme**: listă, creare, editare, suspendare / reactivare, locații, flota, utilizatorii și indicatorii firmei, „lucrează ca această firmă”.
- **Utilizatori**: filtre (rol, firmă, stare, text), crearea operatorilor / mecanicilor, dezactivare, deblocare, resetarea 2FA (cu motiv, în jurnalul de audit); lista neagră a clienților. Conturile B2B (cu contractul-cadru) se creează și se editează din pagina operatorului „Conturi B2B”.
- **Planuri și ateliere**: editabile de Operator și Admin din „Revizii și ateliere”.
- **Rapoarte**: filtrul pe firmă sau global, raportul săptămânal rulat manual, reconstruirea proiecțiilor.
- **Sistem**: jurnalul de notificări (retrimitere), monitorul outbox (reîncercare), starea și joburile, auditul (acțiunile adminilor, comenzile pe rezervări), cererile GDPR, consimțămintele și setările (doar citire, fără secrete).

## Verificarea în browser (`e2e/`)

Scripturi Node cu **playwright-core**, pe un Edge / Chrome deja instalat (fără descărcare de browser; altă cale: `E2E_BROWSER=...`, cu fereastră: `E2E_HEADED=1`). Au nevoie de API (`:5144`, date demo din `seed`, User Secrets cu parola și secretul TOTP ale adminului de Development) și de `npm run dev`. Capturile ajung în `e2e/out/<flux>/` (ignorat de git); ieșirea e 1 la orice problemă (inclusiv erori în consola paginii).

| Script | Ce verifică |
|---|---|
| `npm run e2e:client` | căutare → configurator → login → plată cu card de test → anulare cu penalizarea afișată → contract semnat cu OTP (codul din `.eml`) → estimarea prelungirii → inspecție confirmată cu OTP → facturi → profil (export ZIP) → notificări live → temă întunecată, rusă, mobil → ieșire |
| `npm run e2e:mechanic` | pe tabletă (1024 × 1366): un mecanic nou (`mec-ui-…@e2e.md`) cu 2FA pornit prin API → login cu codul → panou → inspecție de returnare din agendă (citiri, checklist, daună de la predare marcată, daună nouă cu poză) → estimarea cazului (piese + manoperă) → operatorul aprobă și încheie închirierea (API) → formularul de lucrare nouă → lucrarea „Reparație daună” parcursă pas cu pas, cu controlul de calitate picat o dată și trecut apoi → mașina revine în flotă → scadențe, istoric, ateliere → telefon |
| `npm run e2e:admin` | adminul de Development cu 2FA → panou global → firmă nouă (`E2E Rent Admin UI …`) cu o locație → operator nou pentru ea, cu 2FA pornit prin API și resetat de admin cu motiv → un client demo pus și scos din lista neagră → planul unei firme demo editat prin selectorul de firmă (și restaurat) → raport global exportat în Excel, proiecții reconstruite → o notificare retrimisă → outbox, stare și joburi, audit (resetarea apare cu motivul, fără parole), GDPR, setări → „lucrează ca această firmă” |
| `npm run e2e:operator` | un operator nou (`op-ui-…@e2e.md`, creat prin API de admin) cu configurarea forțată a 2FA → panou → confirmare + undo + audit → predare (OTP + semnătură desenată, cash, inspecție, start) → returnare (daună cu poză, estimarea mecanicului demo prin API, aprobare, amenzi, finalizare) → client → flotă (poză, istoric, costuri) → prețuri → plăți → șablon → raport + PDF → tabletă |

Scripturile **schimbă datele demo** (rezervări confirmate, predate, returnate, anulate; facturi, semnături, inspecții și lucrări noi). `tests\e2e\Clear-E2EData.ps1` șterge conturile personalului create de ele; `tests\e2e\Clear-DemoData.ps1` + `seed` readuc datele demo la starea inițială. Ca să poată fi rulate oricând: scriptul operatorului își creează o rezervare de confirmat când nu mai există, iar cel al mecanicului o închiriere completă (rezervare plătită, confirmare, contract semnat cu OTP, predare) când returnările de azi s-au terminat; tot el anulează la început lucrările „(e2e)” rămase deschise de o rulare întreruptă.

## Erori

Orice eșec devine un `ApiError`: status, codul de business (`title` din ProblemDetails, ex. `Booking.VehicleNotAvailable`), detaliul, erorile per câmp și `correlationId`. Dacă API-ul nu răspunde deloc, eroarea are status 0. Pe pagini, `ErrorAlert` afișează mesajul pentru status (401 sesiune expirată, 403 fără acces, 404, 409 conflict cu detaliul, 429 cu secundele din `Retry-After`, 5xx), codul de referință (se poate copia) și butonul „Reîncearcă”. Acțiunile folosesc același text, într-un toast. Erorile de validare ajung pe câmpurile formularului (`applyServerErrors`).

## Teste

`npm test`: 34 de teste:
- **stratul HTTP**: token, refresh cu rotație și retry după 401, refresh înainte de expirare (o singură dată pentru apeluri paralele), sesiune încheiată la refresh respins, ProblemDetails → `ApiError` cu `Retry-After`, eroare de rețea;
- **login în doi pași**: cod 2FA greșit, apoi corect; cod de recuperare; configurarea forțată pentru operator (QR + cheie, primul cod, codurile de recuperare, abia apoi sesiunea); mesaje pentru parolă greșită și cont blocat; validare înainte de apel;
- **configuratorul de rezervare**: oferta live de la `/api/pricing/quote`, extra-uri cu cantitate, cod promo, taxa de predare în altă locație, datele trimise la rezervare (UTC), eroarea API cu correlation id;
- **wizard-ul de predare**: „Gata / Lipsește” pe fiecare pas și startul blocat; confirmarea plății cash după dialog; semnătura desenată pe canvas trimisă ca PNG; startul cu citirile inspecției și cardul garanției;
- **wizard-ul de returnare**: taxele din citirile inspecției și amenzi; aprobarea unui caz estimat (suma), renunțarea cu motiv obligatoriu, finalizarea blocată cât un caz e nedecis, apoi taxele cu dauna aprobată și `FinishRental` cu citirile inspecției;
- **formularul de inspecție (tabletă)**: citirile cu butoanele de nivel și switch-ul de curățenie, checklist-ul cu nota la „Problemă” și „restul sunt în regulă”, o daună de la predare marcată „încă prezentă”, o daună nouă din schiță (zonă → componentă → tip, gravitate; descrierea automată), finalizarea blocată fără kilometraj, apoi mesajul cu daunele noi;
- **stepper-ul lucrării**: pașii făcuți / săriți / curent cu ce așteaptă; o reparație parcursă (diagnostic → piese → „Continuă” → manopera cu descrierea obligatorie → control de calitate picat cu neconformitățile și lucrul redeschis → trecut → închisă);
- **scope-ul de firmă al adminului**: firma aleasă se adaugă doar la apelurile GET de listă, cu numele parametrului fiecărui endpoint, nu înlocuiește un filtru pus de pagină, nu se aplică unui operator, iar o pagină globală cere toate firmele;
- **utilizatorii**: filtrele trimise din URL, resetarea 2FA doar cu motiv, deblocarea unui cont blocat, crearea unui operator pentru o firmă;
- **sistemul**: outbox-ul pe module cu mesajele eșuate și reîncercarea unuia sau a tuturor; jurnalul de notificări și retrimiterea;
- **pagina firmei**: indicatorii, locațiile, datele cerute pentru firma respectivă, suspendarea cu motiv;
- **traduceri**: fiecare cheie `t('…')` din cod există în ro / ru / en, iar fiecare valoare a enum-urilor din OpenAPI afișate în UI (inclusiv cele ale operatorului, mecanicului și adminului: stările vehiculului, documente, cazuri de daună, ordine de lucru și pașii lor, scadențe, zile, rapoarte) are etichetă.
