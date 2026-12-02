# RentCar — frontend

SPA în React 19 + TypeScript + Vite, în afara soluției .NET. Pasul 1 din 4: fundația și **portalul clientului**. Interfețele pentru operator, mecanic și admin urmează în pașii următori; până atunci, personalul are un panou de bază la `/staff`.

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

Conturi demo (după `dotnet run --project src/RentCar.Api -- seed`): de ex. `maria.popa@demo.rentcar.md`, parola `Demo!Rent2026` (vezi `README.md` din rădăcină).

## Scripturi

| Script | Ce face |
|---|---|
| `npm run dev` | server de dezvoltare cu proxy către API |
| `npm run build` | verificare TypeScript (`tsc -b`) + build de producție în `dist/` |
| `npm test` | testele Vitest + Testing Library (o singură rulare); `npm run test:watch` în mod watch |
| `npm run lint` | oxlint |
| `npm run api:generate` | descarcă `openapi/v1.json` de la API-ul pornit în `openapi/rentcar.json` (copie salvată în repo, ca build-ul să nu depindă de backend) și regenerează tipurile `src/api/schema.ts` cu openapi-typescript. Se rulează după orice schimbare de contract în backend |

## Stack și alegeri

- **Mantine 9** ca set de componente, în loc de shadcn/ui. Are tot ce cere aplicația fără Tailwind și fără componente copiate în repo: AppShell pentru layout-urile per rol, temă luminoasă / întunecată cu `localStorageColorSchemeManager`, selectoare de dată și oră (`@mantine/dates`), notificări, modale, Stepper, Timeline, PinInput pentru coduri OTP / 2FA și EmptyState.
- **openapi-typescript + openapi-fetch**: tipuri generate din documentul OpenAPI și un client `fetch` mic, tipizat pe rută. Fără cod generat de întreținut, spre deosebire de orval. Backend-ul descrie numerele ca `number` (`StrictNumberSchemaTransformer`) și enum-urile ca șiruri, cu valorile lor (`ConfigureHttpJsonOptions` + `JsonStringEnumConverter`).
- **TanStack Query** pentru datele de pe server, **React Router 8** (rute încărcate la cerere), **react-hook-form + zod** pentru formulare, **i18next** (ro implicit, ru, en), **@microsoft/signalr** pentru notificări în timp real și **qrcode.react** pentru QR-ul 2FA. **Recharts** e instalat pentru graficele din pașii operator / admin.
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
                contracts, inspections, invoices, profile, notifications (clopoțel + SignalR), auth, staff
  main.tsx      rădăcina de compoziție: SessionStore, createApi, i18n, QueryClient, router (fără stare la nivel de modul)
```

## Erori

Orice eșec devine un `ApiError`: status, codul de business (`title` din ProblemDetails, ex. `Booking.VehicleNotAvailable`), detaliul, erorile per câmp și `correlationId`. Dacă API-ul nu răspunde deloc, eroarea are status 0. Pe pagini, `ErrorAlert` afișează mesajul pentru status (401 sesiune expirată, 403 fără acces, 404, 409 conflict cu detaliul, 429 cu secundele din `Retry-After`, 5xx), codul de referință (se poate copia) și butonul „Reîncearcă”. Acțiunile folosesc același text, într-un toast. Erorile de validare ajung pe câmpurile formularului (`applyServerErrors`).

## Teste

`npm test`: 16 teste:
- **stratul HTTP**: token, refresh cu rotație și retry după 401, refresh înainte de expirare (o singură dată pentru apeluri paralele), sesiune încheiată la refresh respins, ProblemDetails → `ApiError` cu `Retry-After`, eroare de rețea;
- **login în doi pași**: cod 2FA greșit, apoi corect; cod de recuperare; configurarea forțată pentru operator (QR + cheie, primul cod, codurile de recuperare, abia apoi sesiunea); mesaje pentru parolă greșită și cont blocat; validare înainte de apel;
- **configuratorul de rezervare**: oferta live de la `/api/pricing/quote`, extra-uri cu cantitate, cod promo, taxa de predare în altă locație, datele trimise la rezervare (UTC), eroarea API cu correlation id;
- **traduceri**: fiecare cheie `t('…')` din cod există în ro / ru / en, iar fiecare valoare a enum-urilor din OpenAPI afișate în UI are etichetă.
