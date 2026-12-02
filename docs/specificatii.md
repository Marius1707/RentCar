# Platformă de închiriere auto: specificații și patternuri

Rezervări, contracte, inspecții și întreținere. Aplicație web, tip marketplace.

## 1. Scop și utilizatori
- **Marketplace**: mai multe firme de închiriere (parteneri) își publică flota pe platformă. Fiecare firmă are mai multe locații (filiale).
- Mașina poate fi predată în altă locație a aceleiași firme, contra unei taxe.
- **Roluri**:
  - **Client**: caută, rezervă, plătește, semnează contractul, confirmă inspecțiile, vede istoricul și facturile.
  - **Operator** (al unei firme): confirmă rezervările, verifică documentele clientului, face predarea și returnarea, gestionează contractele.
  - **Mecanic** (al unei firme sau atelier extern): face inspecțiile tehnice și lucrările de întreținere.
  - **Admin** (al platformei): gestionează firmele partenere, utilizatorii, setările globale, primește alertele (documente care expiră, revizii scadente), vede rapoartele globale.
  - *Extindere*: **Manager de firmă**, cu rapoarte și flotă doar pentru firma lui.
- Platformă: web, responsive, ca inspecțiile să se poată face de pe tabletă sau telefon.

## 2. Flota
- Date per vehicul: VIN, număr de înmatriculare, marcă, model, an, kilometraj, combustibil, cutie, număr de locuri, clasă, culoare, poze, dotări, locația curentă, firma proprietară.
- Gruparea: pe clase (Economy, Compact, SUV, Premium, Van). Clientul poate rezerva un model anume sau o clasă („sau similar”).
- **Stările vehiculului**: Disponibil → Rezervat → Închiriat → La inspecție → Disponibil. Stări laterale: În service, Avariat, Scos din flotă.
- Documente: RCA, CASCO, ITP, vinietă. Alertă către admin (și firmă) cu 30, 7 și 1 zi înainte de expirare. O mașină cu RCA sau ITP expirat devine automat indisponibilă.

## 3. Rezervări
- Căutare după locație și interval (dată și oră), cu filtre: preț, clasă, cutie, combustibil, număr de locuri, firmă, dotări.
- **Blocare temporară**: cât timp clientul plătește, mașina e blocată (de exemplu 15 minute). Dacă plata nu se face, blocarea expiră.
- După plată, rezervarea are starea „În așteptarea confirmării”. **Operatorul confirmă** sau respinge (respingerea aduce rambursare automată).
- O mașină rezervată devine indisponibilă pe tot intervalul rezervării, plus un **timp tampon** (de exemplu 2 ore) pentru curățare și inspecție.
- **Neprezentare**: clientul are 30 de minute de toleranță. După aceea se aplică penalizare, iar operatorul poate elibera mașina.
- **Prelungire**: se poate prelungi o închiriere în curs dacă intervalul următor e liber. Altfel sistemul propune o altă mașină din aceeași clasă.
- **Anulare**: gratuită cu peste 48 de ore înainte, 50% între 48 și 24 de ore, 100% sub 24 de ore (configurabil per firmă).
- **Stările rezervării**: Draft → Blocată (plată în curs) → Așteaptă confirmare → Confirmată → Activă (închiriere în curs) → Finalizată. Stări laterale: Anulată, Respinsă, Neprezentare, Expirată.

## 4. Prețuri și plăți
- **Tarif orar** pentru închirieri scurte și **tarif zilnic degresiv**: 1–2 zile preț întreg, 3–6 zile −10%, 7–13 zile −20%, 14+ zile −30%.
- Modificatori: sezon (vară sau sărbători +X%), weekend, reduceri pentru clienți fideli, coduri promo.
- **Extra-uri**: scaun copil sau înălțător, GPS, șofer adițional, asigurare extinsă (fără franșiză), kilometri nelimitați, predare în altă locație, livrare și preluare la adresă, anvelope sau lanțuri de iarnă, portbagaj de plafon sau pentru schi, Wi-Fi hotspot, taxa de șofer tânăr (sub 25 de ani, obligatorie automat), permis pentru ieșire din țară (de exemplu Moldova ↔ România).
- **Garanție**: sumă blocată pe card (pre-autorizare) la predare, eliberată după returnare și inspecție, minus eventualele taxe.
- Metode de plată: card online, numerar la ghișeu, transfer bancar (pentru persoane juridice).
- **Taxe după returnare**: combustibil lipsă, depășire de kilometri, întârziere, curățare, amenzi de circulație, daune.
- **Facturi**: generate automat (PDF), numerotare per firmă, TVA. *Extindere*: integrare cu e-Factura (SFS Moldova).

## 5. Clienți și verificare
- Date: nume, telefon, email, IDNP, buletin sau pașaport (poză), permis de conducere (poză, categorie, data emiterii).
- Reguli: vârstă minimă 21 de ani, permis de cel puțin 2 ani. Clasa Premium cere 25 de ani și 3 ani de permis (configurabil).
- Verificarea documentelor: manual, de către operator (aprobă sau respinge). *Extindere*: OCR pentru precompletarea datelor.
- **Lista neagră**: clienți cu daune neachitate, neplăți sau fraudă. Rezervarea lor e blocată automat.
- **Persoane juridice (B2B)**: cont de firmă cu mai mulți șoferi, contract-cadru, facturare lunară.
- Program de fidelitate: puncte per închiriere și niveluri (Bronze, Silver, Gold) cu reduceri.

## 6. Contracte
- Generate automat din rezervarea confirmată: părțile, vehiculul, intervalul, prețul detaliat, extra-urile, garanția, condițiile.
- Export PDF și trimitere pe email.
- Semnare digitală: confirmare prin cod OTP pe SMS sau email, plus semnătură desenată pe ecran la predare.
- **Versionare**: prelungirea sau schimbarea mașinii generează un act adițional. Toate versiunile se păstrează.

## 7. Inspecții
- Fiecare închiriere are două inspecții: **la predare** și **la returnare**.
- Ce se verifică: kilometraj, nivel de combustibil sau baterie, curățenie, dotări prezente, daune.
- **Schița mașinii pe zone** (față, spate, stânga, dreapta, plafon, interior), cu componente (bară, ușă, oglindă, parbriz, jante etc.). Fiecare daună are zonă, componentă, tip (zgârietură, lovitură, crăpătură), gravitate și poze.
- **Comparare automată** predare ↔ returnare. O daună nouă deschide automat un **caz de daună**: mecanicul estimează costul, operatorul aprobă, iar taxa se reține din garanție sau se facturează.
- Clientul confirmă raportul de inspecție prin semnătură sau OTP.

## 8. Întreținere
- Planificarea reviziilor: la X km **sau** la Y luni, după care apare prima.
- Kilometrajul se actualizează automat din inspecții.
- **Ordin de lucru**: tip (revizie, reparație, anvelope, daună), piese, manoperă, cost, atelier intern sau extern, mecanic, durată estimată și reală.
- O mașină în service devine indisponibilă. Rezervările afectate sunt **reasignate automat** pe altă mașină din aceeași clasă și locație, iar dacă nu există, clientul e notificat și i se propun alternative.
- Istoric complet de costuri per mașină și indicatorul „cost întreținere / venit”, ca să se vadă când merită vândută.

## 9. Notificări
- Canale: în aplicație (timp real), email, SMS. *Extindere*: push sau Telegram.
- Evenimente: rezervare creată, confirmată sau respinsă; reamintire cu 24 de ore și cu 2 ore înainte; întârziere la returnare; prelungire; daună nouă; factură emisă; garanție eliberată; documente care expiră (admin); revizie scadentă (admin și mecanic); mașină reasignată.

## 10. Rapoarte
- Ocuparea flotei (%), venit per mașină, clasă, locație sau firmă, costuri de mentenanță, daune per client și per mașină, top extra-uri, rate de anulare și neprezentare.
- Dashboard pentru admin (global) și pentru firmă (doar datele ei).
- Export în PDF, Excel și CSV.

## 11. Aspecte tehnice
- **Arhitectură**: monolit modular. Module: Identity, Partners, Fleet, Booking, Pricing, Payments, Contracts, Inspections, Maintenance, Notifications, Reporting. Facturile (Billing) fac parte din modulul Payments.
- Stack: ASP.NET Core (.NET 10), PostgreSQL, frontend React (sau Angular), stocare de fișiere pentru poze (S3 sau MinIO), SignalR pentru timp real, job-uri programate (Hangfire sau Quartz) pentru expirări și alerte.
- **Multi-tenant**: fiecare firmă vede doar datele ei.
- **Securitate**: autentificare JWT, roluri, 2FA pentru operatori și admin.
- **Audit**: jurnal pentru toate modificările (cine, ce, când).
- **GDPR și legea nr. 133 (RM)**: consimțământ, ștergerea sau anonimizarea datelor la cerere, retenție limitată pentru pozele documentelor.
- **Concurență**: blocare optimistă sau constrângere de suprapunere în baza de date, ca o mașină să nu poată fi rezervată de două ori.
- Integrări prin adaptoare: gateway de plăți (de exemplu MAIB sau Stripe), SMS, email, hărți, e-Factura.
- Fără Singleton: serviciile partajate sunt gestionate de containerul de Dependency Injection.

## 12. Patternuri (15 principale, fără Singleton)
| # | Tip | Pattern | Modul | Utilizare |
|---|---|---|---|---|
| 1 | Creațional | Factory Method | Inspections | `InspectionCreator` creează `PickupInspection` sau `ReturnInspection`, fiecare cu checklist propriu |
| 2 | Creațional | Abstract Factory | Payments | Familii Card, Cash sau Transfer: `PaymentProcessor`, `DepositHandler`, `RefundHandler` compatibile |
| 3 | Creațional | Builder | Contracts / Payments | Construirea contractului, a actului adițional și a facturii, cu multe câmpuri opționale |
| 4 | Structural | Adapter | Payments / Notifications | Gateway-uri de plată, furnizori SMS, e-Factura, aduse la o interfață internă comună |
| 5 | Structural | Bridge | Reporting | Rapoarte (ocupare, venituri, mentenanță) × exportatoare (PDF, Excel, CSV) |
| 6 | Structural | Composite | Inspections / Partners | Mașină → zone → componente → daune; Firmă → locații → vehicule |
| 7 | Structural | Decorator | Pricing | Extra-uri peste prețul de bază: `Gps(ChildSeat(BaseRental))` |
| 8 | Structural | Facade | Booking | `RentalFacade.StartRental()` coordonează contractul, garanția, inspecția și schimbarea stării |
| 9 | Structural | Proxy | Partners / Reporting | Proxy de protecție multi-tenant (operatorul vede doar firma lui), proxy cu cache pentru căutare |
| 10 | Comportamental | State | Fleet / Booking | Stările vehiculului și ale rezervării, cu tranzițiile permise |
| 11 | Comportamental | Strategy | Pricing | Tarif orar, zilnic degresiv, sezonier, B2B, fidelitate |
| 12 | Comportamental | Chain of Responsibility | Booking | Validare: disponibilitate → vârstă și permis → listă neagră → documente aprobate → garanție posibilă |
| 13 | Comportamental | Observer | Notifications | Evenimentele de domeniu notifică clientul, operatorul, adminul și mecanicul |
| 14 | Comportamental | Command | Booking / Admin | Acțiunile operatorului (Confirmă, Prelungește, Anulează, Reasignează) ca obiecte, cu undo și audit |
| 15 | Comportamental | Template Method | Maintenance / Reporting | Scheletul ordinului de lucru și al generării rapoartelor |

**Rezerve**: Memento (versiunile contractului sau draftul rezervării), Visitor (calculul costului daunelor pe arborele Composite), Prototype („rezervă din nou la fel”), Mediator (coordonarea predării între operator, mecanic și client), Iterator (parcurgerea flotei sau a cozii de ordine de lucru).
