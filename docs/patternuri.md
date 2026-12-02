# RentCar — patternurile de proiectare

Cele 15 patternuri din specificație (§12) și cele 4 de rezervă folosite. Pentru fiecare: **problema** rezolvată, **clasele** implicate, **fișierele** (căi relative la `src/Modules/`) și o **diagramă de clase**. Singleton nu e folosit nicăieri: obiectele partajate sunt gestionate de containerul de DI (durata de viață se alege doar la înregistrare).

| # | Pattern | Tip | Modul | Fișierul principal |
|---|---|---|---|---|
| 1 | Factory Method | creațional | Inspections | `RentCar.Modules.Inspections/Domain/Creation/InspectionCreators.cs` |
| 2 | Abstract Factory | creațional | Payments | `RentCar.Modules.Payments/Application/Methods/PaymentMethodFactories.cs` |
| 3 | Builder | creațional | Contracts / Payments | `RentCar.Modules.Contracts/Domain/Building/*.cs`, `RentCar.Modules.Payments/Domain/Invoicing/InvoiceBuilder.cs` |
| 4 | Adapter | structural | Payments / Notifications | `RentCar.Modules.Payments/Application/Gateways/IPaymentGateway.cs`, `RentCar.Modules.Notifications/Application/Channels/INotificationChannel.cs` |
| 5 | Bridge | structural | Reporting | `RentCar.Modules.Reporting/Application/Reports/ReportGenerator.cs`, `Infrastructure/Export/ReportExporters.cs` |
| 6 | Composite | structural | Inspections / Partners | `RentCar.Modules.Inspections/Domain/Tree/InspectionNodes.cs`, `RentCar.Modules.Partners/Domain/Structure/OrganizationNode.cs` |
| 7 | Decorator | structural | Pricing | `RentCar.Modules.Pricing/Domain/Calculation/Components/RentalPriceComponents.cs` |
| 8 | Facade | structural | Booking | `RentCar.Modules.Booking/Application/RentalFacade.cs` |
| 9 | Proxy | structural | Partners (și toate) / Reporting | `Tenant*Proxy` în fiecare modul, `RentCar.Modules.Reporting/Application/Dashboard/Dashboard.cs` |
| 10 | State | comportamental | Fleet / Booking | `RentCar.Modules.Fleet/Domain/Vehicles/States/`, `RentCar.Modules.Booking/Domain/States/BookingStates.cs` |
| 11 | Strategy | comportamental | Pricing | `RentCar.Modules.Pricing/Domain/Calculation/Strategies/PricingStrategies.cs` |
| 12 | Chain of Responsibility | comportamental | Booking | `RentCar.Modules.Booking/Application/Validation/` |
| 13 | Observer | comportamental | Notifications | `RentCar.Modules.Notifications/Application/Observers/` |
| 14 | Command | comportamental | Booking | `RentCar.Modules.Booking/Application/Commands/` |
| 15 | Template Method | comportamental | Maintenance / Reporting | `RentCar.Modules.Maintenance/Application/Processes/WorkOrderProcess.cs`, `RentCar.Modules.Reporting/Application/Reports/ReportGenerator.cs` |
| R | Prototype | creațional | Booking | `RentCar.Modules.Booking/Domain/Booking.cs` |
| R | Memento | comportamental | Contracts | `RentCar.Modules.Contracts/Domain/Versioning/` |
| R | Visitor | comportamental | Inspections | `RentCar.Modules.Inspections/Domain/Tree/InspectionVisitors.cs` |
| R | Mediator | comportamental | Maintenance | `RentCar.Modules.Maintenance/Application/Mediation/MaintenanceMediator.cs` |

---

## 1. Factory Method — inspecțiile

**Problema.** O inspecție la predare, una la returnare și una de mentenanță au checklist-uri, reguli și date diferite, dar sunt create în același flux (API, `RentalFacade`, controlul de calitate din Maintenance). Codul care cere o inspecție nu trebuie să știe ce clasă concretă construiește.

**Clasele.** Creatorul abstract `InspectionCreator` cu metoda-fabrică `CreateInspection()`; creatorii concreți `PickupInspectionCreator`, `ReturnInspectionCreator`, `MaintenanceInspectionCreator`; produsele `PickupInspection`, `ReturnInspection`, `MaintenanceInspection` (moștenire TPH în EF); `InspectionCreatorProvider` alege creatorul după tip.

**Fișierele.** `RentCar.Modules.Inspections/Domain/Creation/InspectionCreators.cs`, `Domain/Inspection.cs`, `Application/InspectionServices.cs`.

```mermaid
classDiagram
    class InspectionCreator {
        <<abstract>>
        +Create(request) Inspection
        #CreateInspection(request)* Inspection
        #Checklist(request)* items
    }
    class Inspection { <<abstract>> }
    InspectionCreator <|-- PickupInspectionCreator
    InspectionCreator <|-- ReturnInspectionCreator
    InspectionCreator <|-- MaintenanceInspectionCreator
    Inspection <|-- PickupInspection
    Inspection <|-- ReturnInspection
    Inspection <|-- MaintenanceInspection
    PickupInspectionCreator ..> PickupInspection : creează
    ReturnInspectionCreator ..> ReturnInspection : creează
    MaintenanceInspectionCreator ..> MaintenanceInspection : creează
    InspectionCreatorProvider --> InspectionCreator : alege după InspectionKind
```

## 2. Abstract Factory — metodele de plată

**Problema.** Fiecare metodă de plată (card, numerar, transfer bancar) are o familie de operații care trebuie să meargă împreună: încasarea, garanția și rambursarea. Un card se încasează prin gateway, garanția e o pre-autorizare, rambursarea se face pe card; la numerar totul trece prin ghișeu și confirmarea operatorului; la B2B, prin contractul-cadru. Amestecul (încasare pe card + rambursare la ghișeu) nu trebuie să fie posibil.

**Clasele.** `IPaymentMethodFactory` (creează `IPaymentProcessor`, `IDepositHandler`, `IRefundHandler`); fabricile concrete `CardPaymentFactory`, `CashPaymentFactory`, `BankTransferPaymentFactory`; produsele concrete (`CardPaymentProcessor`, `CashDepositHandler`, `CounterRefundHandler`, `FrameworkContractDepositHandler` …); `PaymentMethodFactoryProvider` alege familia după `PaymentMethod`.

**Fișierele.** `RentCar.Modules.Payments/Application/Methods/PaymentMethodFactories.cs`, `Application/PaymentService.cs`.

```mermaid
classDiagram
    class IPaymentMethodFactory {
        <<interface>>
        +CreateProcessor() IPaymentProcessor
        +CreateDepositHandler() IDepositHandler
        +CreateRefundHandler() IRefundHandler
    }
    class IPaymentProcessor { <<interface>> }
    class IDepositHandler { <<interface>> }
    class IRefundHandler { <<interface>> }
    IPaymentMethodFactory <|.. CardPaymentFactory
    IPaymentMethodFactory <|.. CashPaymentFactory
    IPaymentMethodFactory <|.. BankTransferPaymentFactory
    IPaymentProcessor <|.. CardPaymentProcessor
    IPaymentProcessor <|.. CashPaymentProcessor
    IPaymentProcessor <|.. BankTransferPaymentProcessor
    IDepositHandler <|.. CardDepositHandler
    IDepositHandler <|.. CashDepositHandler
    IDepositHandler <|.. FrameworkContractDepositHandler
    IRefundHandler <|.. CardRefundHandler
    IRefundHandler <|.. CounterRefundHandler
    CardPaymentFactory ..> CardPaymentProcessor
    CardPaymentFactory ..> CardDepositHandler
    CardPaymentFactory ..> CardRefundHandler
    PaymentMethodFactoryProvider --> IPaymentMethodFactory
```

## 3. Builder — contractul, actul adițional, factura

**Problema.** Un contract are multe părți, unele opționale (șofer suplimentar, clauza B2B, extra-uri, garanție, condițiile firmei, semnături), iar o factură are antet, cumpărător persoană sau firmă, linii cu TVA, perioadă (B2B lunar), notă. Construcția pas cu pas, cu validare la final, evită constructorii cu zeci de parametri și obiectele pe jumătate valide.

**Clasele.** `RentalContractBuilder` (părți → vehicul → interval → preț → extra-uri → garanție → condiții → semnături), `AddendumBuilder` (prelungire, schimbarea mașinii), directorul `ContractDirector` (rețete: contract standard, B2B, act adițional); `InvoiceBuilder` + `InvoiceDirector` (factură de închiriere, de taxe, de penalizare, lunară B2B, de daună târzie).

**Fișierele.** `RentCar.Modules.Contracts/Domain/Building/RentalContractBuilder.cs`, `AddendumBuilder.cs`, `ContractDirector.cs`; `RentCar.Modules.Payments/Domain/Invoicing/InvoiceBuilder.cs`.

```mermaid
classDiagram
    class RentalContractBuilder {
        +WithParties(...)
        +WithVehicle(...)
        +WithInterval(...)
        +WithPrice(...)
        +WithExtras(...)
        +WithDeposit(...)
        +WithTerms(...)
        +Build() Result~RentalContract~
    }
    class ContractDirector {
        +BuildStandard(source)
        +BuildCorporate(source)
        +BuildAddendum(contract, change)
    }
    class InvoiceBuilder {
        +ForPartner(...)
        +ToCustomer(...) / ToCompany(...)
        +AddLine(...)
        +Build() Invoice
    }
    ContractDirector --> RentalContractBuilder
    ContractDirector --> AddendumBuilder
    InvoiceDirector --> InvoiceBuilder
    RentalContractBuilder ..> RentalContract : construiește
    InvoiceBuilder ..> Invoice : construiește
```

## 4. Adapter — gateway-uri de plată și canale de notificare

**Problema.** Furnizorii externi au API-uri diferite (MAIB vs. Stripe; furnizorii de SMS cu obiecte de cerere, adrese `tel:` și statusuri text vs. apeluri poziționale cu coduri numerice; SMTP; SignalR). Aplicația vrea o singură interfață internă, ca furnizorul să se schimbe dintr-o setare.

**Clasele.** Ținta `IPaymentGateway` cu adaptoarele `FakeMaibGateway`, `FakeStripeGateway` (activ din `Payments:Gateway`); ținta `INotificationChannel` cu `InAppChannel` (bază de date + SignalR), `EmailChannel` (MailKit), `FakeOrangeSmsAdapter` și `FakeMoldcellSmsAdapter` peste furnizorii simulați `FakeOrangeSmsApi`, `FakeMoldcellSmsClient` (activ din `Notifications:Sms:Provider`).

**Fișierele.** `RentCar.Modules.Payments/Application/Gateways/IPaymentGateway.cs`, `Infrastructure/Gateways/Maib/`, `Infrastructure/Gateways/Stripe/`; `RentCar.Modules.Notifications/Application/Channels/INotificationChannel.cs`, `Infrastructure/Channels/`.

```mermaid
classDiagram
    class INotificationChannel {
        <<interface>>
        +Channel
        +SendAsync(delivery) ChannelResult
    }
    INotificationChannel <|.. InAppChannel
    INotificationChannel <|.. EmailChannel
    INotificationChannel <|.. FakeOrangeSmsAdapter
    INotificationChannel <|.. FakeMoldcellSmsAdapter
    FakeOrangeSmsAdapter --> FakeOrangeSmsApi : adaptează
    FakeMoldcellSmsAdapter --> FakeMoldcellSmsClient : adaptează
    class IPaymentGateway {
        <<interface>>
        +ChargeAsync(request) GatewayResponse
        +AuthorizeAsync / CaptureAsync / ReleaseAsync / RefundAsync
    }
    IPaymentGateway <|.. FakeMaibGateway
    IPaymentGateway <|.. FakeStripeGateway
```

## 5. Bridge — rapoarte × exportatoare

**Problema.** Șapte rapoarte (ocupare, venituri, costuri de întreținere, daune, extra-uri, anulări / neprezentări, sumar săptămânal) trebuie exportate în patru formate (JSON, PDF, Excel, CSV). Cu moștenire simplă ar fi 28 de clase; un format nou ar însemna încă 7.

**Clasele.** Abstracția `Report` ține o referință la implementorul `IReportExporter` („podul”); abstracțiile rafinate sunt rapoartele concrete. Implementorii: `JsonReportExporter`, `PdfReportExporter` (QuestPDF), `ExcelReportExporter` (ClosedXML), `CsvReportExporter`; ei văd doar `ReportDocument`. `ReportFactory.Create(kind, format)` le combină la rulare.

**Fișierele.** `RentCar.Modules.Reporting/Application/Reports/ReportGenerator.cs`, `Reports.cs`, `Infrastructure/Export/ReportExporters.cs`, `Domain/Documents/ReportDocument.cs`.

```mermaid
classDiagram
    class Report {
        <<abstract>>
        #Exporter IReportExporter
        +Kind
        +GenerateAsync(parameters)* ReportFile
    }
    class IReportExporter {
        <<interface>>
        +Format
        +Export(ReportDocument) ReportFile
    }
    Report o--> IReportExporter : pod
    Report <|-- ReportGenerator~TData~
    ReportGenerator~TData~ <|-- OccupancyReport
    ReportGenerator~TData~ <|-- RevenueReport
    ReportGenerator~TData~ <|-- MaintenanceCostReport
    ReportGenerator~TData~ <|-- DamageReport
    ReportGenerator~TData~ <|-- ExtrasReport
    ReportGenerator~TData~ <|-- CancellationNoShowReport
    ReportGenerator~TData~ <|-- WeeklySummaryReport
    IReportExporter <|.. PdfReportExporter
    IReportExporter <|.. ExcelReportExporter
    IReportExporter <|.. CsvReportExporter
    IReportExporter <|.. JsonReportExporter
    ReportFactory ..> Report : creează(kind, exporter)
```

## 6. Composite — firma și inspecția ca arbori

**Problema.** Firma are locații, locațiile au vehicule, iar totalurile (număr de vehicule, disponibile) se cer la orice nivel. Inspecția are mașina → zone → componente → daune, iar întrebările (număr de daune, gravitatea maximă, daunele noi față de predare) se pun la fel pe întreg sau pe o parte. Clientul codului trebuie să trateze uniform frunzele și grupurile.

**Clasele.** Partners: `OrganizationNode` (componenta), `CompositeNode`, `PartnerNode`, `LocationNode`, frunza `VehicleNode`, `OrganizationTreeBuilder`. Inspections: `IInspectionNode` (`DamageCount`, `MaxSeverity`, `NewDamagesComparedTo`, `Accept`), grupurile `InspectionNodeGroup` → `VehicleNode`, `ZoneNode`, `ComponentNode`, frunza `DamageNode`, `InspectionTreeBuilder`.

**Fișierele.** `RentCar.Modules.Partners/Domain/Structure/OrganizationNode.cs`, `OrganizationTreeBuilder.cs`; `RentCar.Modules.Inspections/Domain/Tree/InspectionNodes.cs`.

```mermaid
classDiagram
    class IInspectionNode {
        <<interface>>
        +DamageCount
        +MaxSeverity
        +Accept(visitor)
    }
    class InspectionNodeGroup {
        <<abstract>>
        -children IInspectionNode[]
    }
    IInspectionNode <|.. InspectionNodeGroup
    IInspectionNode <|.. DamageNode
    InspectionNodeGroup <|-- VehicleNode
    InspectionNodeGroup <|-- ZoneNode
    InspectionNodeGroup <|-- ComponentNode
    InspectionNodeGroup o--> IInspectionNode : copii
    class OrganizationNode { <<abstract>> +VehicleCount }
    OrganizationNode <|-- CompositeNode
    CompositeNode <|-- PartnerNode
    CompositeNode <|-- LocationNode
    OrganizationNode <|-- VehicleNodeP["VehicleNode (Partners)"]
    CompositeNode o--> OrganizationNode : copii
```

## 7. Decorator — extra-urile peste prețul de bază

**Problema.** Prețul unei închirieri e prețul de bază plus orice combinație de extra-uri (GPS, scaun copil, asigurare completă, șofer suplimentar …), fiecare cu regula lui (pe zi / pe închiriere, cantitate). O clasă per combinație e imposibilă; un `switch` mare încalcă Open/Closed.

**Clasele.** Componenta `IRentalPriceComponent` (`GetPrice`, `GetBreakdown`); componenta concretă `BaseRentalPrice`; decoratorul abstract `RentalExtraDecorator`; 12 decoratori concreți (`Gps`, `ChildSeat`, `FullInsurance`, `AdditionalDriver`, `UnlimitedKm`, `OneWayDropOff`, `AddressDelivery`, `WinterEquipment`, `RoofRack`, `WifiHotspot`, `CrossBorderPermit`, `YoungDriverFee` — adăugat automat). Exemplu: `Gps(ChildSeat(BaseRentalPrice))`. Fiecare linie de extra poartă tipul (`PriceLine.Extra`), folosit de Reporting pentru venitul per extra.

**Fișierele.** `RentCar.Modules.Pricing/Domain/Calculation/Components/RentalPriceComponents.cs`, `Domain/Calculation/QuoteCalculator.cs`.

```mermaid
classDiagram
    class IRentalPriceComponent {
        <<interface>>
        +GetPrice() decimal
        +GetBreakdown() PriceLine[]
    }
    IRentalPriceComponent <|.. BaseRentalPrice
    IRentalPriceComponent <|.. RentalExtraDecorator
    RentalExtraDecorator o--> IRentalPriceComponent : inner
    class RentalExtraDecorator { <<abstract>> +Type ExtraType }
    RentalExtraDecorator <|-- Gps
    RentalExtraDecorator <|-- ChildSeat
    RentalExtraDecorator <|-- FullInsurance
    RentalExtraDecorator <|-- AdditionalDriver
    RentalExtraDecorator <|-- YoungDriverFee
    RentalExtraDecorator <|-- AlteExtra["… alte 7 extra-uri"]
```

## 8. Facade — predarea și returnarea mașinii

**Problema.** Predarea atinge cinci module: plata cash trebuie confirmată (Payments), contractul semnat fără acte adiționale nesemnate (Contracts), garanția blocată (Payments), inspecția făcută (Inspections), apoi rezervarea și mașina trec în Active / Rented (Booking, Fleet prin eveniment). Returnarea: inspecția, cazurile de daună decise, taxele calculate, garanția reținută / eliberată. Operatorul vrea un singur apel, cu compensare dacă un pas pică.

**Clasele.** `RentalFacade` (`StartRentalAsync`, `FinishRentalAsync`) folosește `IRentalContractService`, `IPaymentService`, `IInspectionService`, `IBookingRepository`, `ReturnFeeCalculator`.

**Fișierele.** `RentCar.Modules.Booking/Application/RentalFacade.cs`.

```mermaid
classDiagram
    class RentalFacade {
        +StartRentalAsync(bookingId, request)
        +FinishRentalAsync(bookingId, request)
    }
    RentalFacade --> IRentalContractService : contract semnat?
    RentalFacade --> IPaymentService : cash confirmat, garanție
    RentalFacade --> IInspectionService : inspecție predare / returnare
    RentalFacade --> IBookingRepository
    RentalFacade --> ReturnFeeCalculator : taxe după returnare
    BookingOperatorService --> RentalFacade
```

## 9. Proxy — protecție multi-tenant și cache

**Problema.** (a) Un operator trebuie să vadă și să modifice doar datele firmei lui, iar regula nu trebuie împrăștiată prin fiecare serviciu. (b) Dashboard-ul e cerut des și e scump de calculat, dar trebuie să arate imediat datele noi.

**Clasele.** (a) Proxy-uri de protecție cu aceeași interfață ca serviciul real: `TenantPartnerServiceProxy`, `TenantVehicleServiceProxy`, `TenantPricingAdminServiceProxy`, `TenantBookingOperatorServiceProxy`, `TenantPaymentOperatorServiceProxy`, `TenantContractServiceProxy`, `TenantInspectionApiProxy`, `TenantMaintenanceApiProxy`, `TenantReportingApiProxy` — 404 pentru altă firmă, 403 pentru rolul greșit. (b) Proxy cu cache: `CachingReportProxy` peste `DashboardService` (același `IDashboardService`), cu `IMemoryCache` și versiunile din `IReportCacheInvalidator`, incrementate de proiecții doar când un eveniment schimbă datele.

**Fișierele.** `RentCar.Modules.Partners/Application/TenantPartnerServiceProxy.cs`, `RentCar.Modules.Fleet/Application/Vehicles/TenantVehicleServiceProxy.cs` (și omologii din celelalte module), `RentCar.Modules.Reporting/Application/Dashboard/Dashboard.cs`, `Application/Projections/ReportingProjector.cs`.

```mermaid
classDiagram
    class IDashboardService {
        <<interface>>
        +GetKpisAsync(partnerId)
        +GetSeriesAsync(query)
    }
    IDashboardService <|.. DashboardService
    IDashboardService <|.. CachingReportProxy
    CachingReportProxy o--> DashboardService : real subject
    CachingReportProxy --> IReportCacheInvalidator : versiunea firmei
    ReportingProjector --> IReportCacheInvalidator : Invalidate(partner)
    class IVehicleService { <<interface>> }
    IVehicleService <|.. VehicleService
    IVehicleService <|.. TenantVehicleServiceProxy
    TenantVehicleServiceProxy o--> VehicleService
    TenantVehicleServiceProxy --> ICurrentUser : CanAccessPartner
```

## 10. State — vehiculul și rezervarea

**Problema.** Vehiculul (Available, Reserved, Rented, UnderInspection, InService, Damaged, Decommissioned) și rezervarea (Draft, Held, PendingConfirmation, Confirmed, Active, Completed, Cancelled, Rejected, NoShow, Expired) au tranziții permise care depind de starea curentă. Un `switch` pe status în fiecare metodă ar fi fragil.

**Clasele.** Contextul `Vehicle` / `Booking` delegă stării curente (`VehicleState` / `BookingState`, reconstruite din statusul persistat); fiecare stare concretă suprascrie doar tranzițiile pe care le permite, restul răspund cu eroare.

**Fișierele.** `RentCar.Modules.Fleet/Domain/Vehicles/States/*.cs`, `Domain/Vehicles/Vehicle.cs`; `RentCar.Modules.Booking/Domain/States/BookingStates.cs`, `Domain/Booking.cs`.

```mermaid
classDiagram
    class BookingState {
        <<abstract>>
        +Status
        +Hold(b) / Pay(b) / Confirm(b) / Cancel(b) / Start(b) / Complete(b) …
    }
    Booking --> BookingState : State
    BookingState <|-- HeldState
    BookingState <|-- PendingConfirmationState
    BookingState <|-- ConfirmedState
    BookingState <|-- ActiveState
    BookingState <|-- CompletedState
    BookingState <|-- AlteStari["Draft, Cancelled, Rejected, NoShow, Expired"]
    class VehicleState { <<abstract>> +Reserve() +StartRental() +Return() +SendToService() … }
    Vehicle --> VehicleState : State
    VehicleState <|-- AvailableState
    VehicleState <|-- ReservedState
    VehicleState <|-- RentedState
    VehicleState <|-- UnderInspectionState
    VehicleState <|-- InServiceState
    VehicleState <|-- DamagedState
    VehicleState <|-- DecommissionedState
```

## 11. Strategy — modul de calcul al prețului

**Problema.** Prețul de bază se calculează diferit după situație: tarif orar (sub o zi), zilnic cu trepte de durată, sezonier, B2B (contract-cadru), cu reducere de fidelitate. Algoritmul se alege la rulare, iar unul nou nu trebuie să modifice calculatorul.

**Clasele.** `IPricingStrategy`; `HourlyPricingStrategy`, `DailyTieredPricingStrategy`, `SeasonalPricingStrategy`, `CorporatePricingStrategy`, `LoyaltyPricingStrategy`; `PricingStrategyResolver` alege strategia (contextul e `QuoteCalculator`).

**Fișierele.** `RentCar.Modules.Pricing/Domain/Calculation/Strategies/PricingStrategies.cs`, `Domain/Calculation/QuoteCalculator.cs`.

```mermaid
classDiagram
    class IPricingStrategy {
        <<interface>>
        +Calculate(context) StrategyResult
    }
    IPricingStrategy <|.. HourlyPricingStrategy
    IPricingStrategy <|.. DailyTieredPricingStrategy
    IPricingStrategy <|.. SeasonalPricingStrategy
    IPricingStrategy <|.. CorporatePricingStrategy
    IPricingStrategy <|.. LoyaltyPricingStrategy
    PricingStrategyResolver --> IPricingStrategy : alege
    QuoteCalculator --> PricingStrategyResolver
```

## 12. Chain of Responsibility — validarea rezervării

**Problema.** O rezervare trece prin verificări independente, într-o ordine care se poate schimba: disponibilitatea mașinii → documentele mașinii (RCA / ITP) → vârsta și vechimea permisului → lista neagră → documentele clientului aprobate → garanția posibilă. Prima verificare care pică oprește lanțul cu un mesaj clar.

**Clasele.** `IBookingValidator`, handlerul abstract `BookingValidationHandler` (`SetNext`, `HandleAsync`); handlerele `VehicleAvailabilityHandler`, `VehicleDocumentsHandler`, `DriverEligibilityHandler`, `BlacklistHandler`, `CustomerDocumentsApprovedHandler`, `DepositCoverageHandler`; `BookingValidationChain` le leagă (ordinea se configurează în `BookingModule.cs`; un lanț complet și unul doar pentru vehicul).

**Fișierele.** `RentCar.Modules.Booking/Application/Validation/BookingValidationHandlers.cs`, `BookingValidationChain.cs`, `BookingModule.cs`.

```mermaid
classDiagram
    class BookingValidationHandler {
        <<abstract>>
        -next BookingValidationHandler
        +SetNext(next)
        +ValidateAsync(context) Result
        #CheckAsync(context)* Result
    }
    IBookingValidator <|.. BookingValidationHandler
    BookingValidationHandler <|-- VehicleAvailabilityHandler
    BookingValidationHandler <|-- VehicleDocumentsHandler
    BookingValidationHandler <|-- DriverEligibilityHandler
    BookingValidationHandler <|-- BlacklistHandler
    BookingValidationHandler <|-- CustomerDocumentsApprovedHandler
    BookingValidationHandler <|-- DepositCoverageHandler
    BookingValidationHandler o--> BookingValidationHandler : next
```

## 13. Observer — notificările

**Problema.** Același eveniment (rezervare confirmată, caz de daună de estimat, document care expiră) interesează destinatari diferiți — clientul, operatorii firmei, mecanicii, adminii — fiecare cu regulile lui. Sursa evenimentelor nu trebuie să știe cine ascultă; un tip nou de destinatar nu trebuie să schimbe sursa.

**Clasele.** Subiectul `INotificationEventPublisher` / `NotificationEventPublisher` (`Subscribe`, `Unsubscribe`, `PublishAsync`), alimentat de `IntegrationEventTranslator` (evenimentele din outbox-urile modulelor) și de `ReminderService`; observatorii `INotificationObserver` → `NotificationObserver` → `ClientNotificationObserver`, `OperatorNotificationObserver`, `MechanicNotificationObserver`, `AdminNotificationObserver`, care aleg destinatarii și îi dau `NotificationDispatcher`-ului.

**Fișierele.** `RentCar.Modules.Notifications/Application/Observers/NotificationEventPublisher.cs`, `NotificationObservers.cs`, `Application/Translation/IntegrationEventTranslator.cs`.

```mermaid
classDiagram
    class INotificationEventPublisher {
        <<interface>>
        +Subscribe(observer)
        +Unsubscribe(observer)
        +PublishAsync(event)
    }
    class INotificationObserver {
        <<interface>>
        +Topics
        +OnEventAsync(event)
    }
    INotificationEventPublisher <|.. NotificationEventPublisher
    NotificationEventPublisher o--> INotificationObserver : abonați
    INotificationObserver <|.. NotificationObserver
    NotificationObserver <|-- ClientNotificationObserver
    NotificationObserver <|-- OperatorNotificationObserver
    NotificationObserver <|-- MechanicNotificationObserver
    NotificationObserver <|-- AdminNotificationObserver
    IntegrationEventTranslator --> INotificationEventPublisher : publică
    NotificationObserver --> NotificationDispatcher : destinatari
```

## 14. Command — acțiunile operatorului, cu undo și audit

**Problema.** Acțiunile operatorului pe o rezervare (confirmă, respinge, anulează, neprezentare, prelungește, reasignează) trebuie jurnalizate (cine, ce, când, cu ce parametri) și unele trebuie să se poată anula (undo pentru ultima acțiune), cu efectele în celelalte module (contract, plăți, Fleet).

**Clasele.** `IBookingCommand`, baza `BookingCommand<TParameters>` (`ExecuteAsync`, `UndoAsync`, `SupportsUndo`); comenzile concrete `ConfirmBookingCommand`, `RejectBookingCommand`, `CancelBookingCommand`, `MarkNoShowCommand`, `ExtendBookingCommand`, `ReassignVehicleCommand`; invocatorul `BookingCommandInvoker` (execută, scrie `BookingAuditEntry`, face undo); `BookingCommandFactory`.

**Fișierele.** `RentCar.Modules.Booking/Application/Commands/*.cs`, `Domain/BookingAuditEntry.cs`.

```mermaid
classDiagram
    class IBookingCommand {
        <<interface>>
        +Action
        +SupportsUndo
        +ExecuteAsync(booking)
        +UndoAsync(booking, state)
    }
    IBookingCommand <|.. BookingCommand~TParameters~
    BookingCommand~TParameters~ <|-- ConfirmBookingCommand
    BookingCommand~TParameters~ <|-- RejectBookingCommand
    BookingCommand~TParameters~ <|-- CancelBookingCommand
    BookingCommand~TParameters~ <|-- MarkNoShowCommand
    BookingCommand~TParameters~ <|-- ExtendBookingCommand
    BookingCommand~TParameters~ <|-- ReassignVehicleCommand
    BookingCommandInvoker --> IBookingCommand : execută / undo
    BookingCommandInvoker --> BookingAuditEntry : jurnal
    BookingCommandFactory ..> IBookingCommand : creează
```

## 15. Template Method — ordinul de lucru și generarea rapoartelor

**Problema.** (a) Orice ordin de lucru (revizie, reparație, anvelope, reparație de daună) parcurge aceiași pași — Open → ScheduleWorkshop → Diagnose → ReserveParts → PerformWork → QualityCheck → Close — dar fiecare tip face altfel unii pași și sare peste alții; ordinul durează zile, deci procesul trebuie să se oprească la pasul care așteaptă și să se reia. (b) Orice raport: validarea parametrilor → colectarea datelor → agregarea → modelul comun (antet, filtre) → exportul.

**Clasele.** (a) `WorkOrderProcess.ExecuteAsync()` nevirtuală fixează pașii; `ScheduledServiceWorkOrder`, `RepairWorkOrder`, `TireChangeWorkOrder`, `DamageRepairWorkOrder` suprascriu `PerformWorkAsync` și hook-urile (`IncludesDiagnose`, `IncludesQualityCheck`, `RequiresParts`, `StandardParts`, `OnClosingAsync`). (b) `ReportGenerator<TData>.GenerateAsync()` e `sealed override`; rapoartele suprascriu doar `CollectDataAsync` și `Aggregate`.

**Fișierele.** `RentCar.Modules.Maintenance/Application/Processes/WorkOrderProcess.cs`; `RentCar.Modules.Reporting/Application/Reports/ReportGenerator.cs`, `Reports.cs`.

```mermaid
classDiagram
    class WorkOrderProcess {
        <<abstract>>
        +ExecuteAsync(order) «template, nevirtuală»
        #PerformWorkAsync(order)*
        #IncludesDiagnose bool
        #IncludesQualityCheck bool
        #RequiresParts bool
        #OnClosingAsync(order)
    }
    WorkOrderProcess <|-- ScheduledServiceWorkOrder
    WorkOrderProcess <|-- RepairWorkOrder
    WorkOrderProcess <|-- TireChangeWorkOrder
    WorkOrderProcess <|-- DamageRepairWorkOrder
    class ReportGenerator~TData~ {
        <<abstract>>
        +GenerateAsync(p) «sealed: Validate → Collect → Aggregate → Build → Export»
        #CollectDataAsync(p, period)* TData
        #Aggregate(data, p, period)* ReportBody
    }
    ReportGenerator~TData~ <|-- RevenueReport
    ReportGenerator~TData~ <|-- OccupancyReport
    ReportGenerator~TData~ <|-- AlteRapoarte["… alte 5 rapoarte"]
```

---

## Rezerve

### Prototype — „rezervă din nou la fel”

**Problema.** Clientul vrea să repete o închiriere (aceeași mașină, aceleași locații și extra-uri) pentru alte date, fără să refacă formularul. **Clasele.** `Booking.CloneForRebooking(pickupAt, returnAt)` creează o ciornă nouă din prototip (fără codul promo); `ClientBookingService.RebookAsync`. **Fișierele.** `RentCar.Modules.Booking/Domain/Booking.cs`, `Application/ClientBookingService.cs`.

```mermaid
classDiagram
    class Booking {
        +CloneForRebooking(pickupAt, returnAt) Booking
        +RebookedFromId
    }
    Booking ..> Booking : clonă (Draft)
    ClientBookingService --> Booking : RebookAsync
```

### Memento — versiunile contractului

**Problema.** Fiecare act adițional (prelungire, schimbarea mașinii) schimbă contractul; versiunile anterioare trebuie păstrate exact (cu hash-ul lor) și comparabile, fără ca alt cod să le modifice. **Clasele.** Originatorul `RentalContract` (`CreateMemento`, `Amend`); memento-ul imutabil `ContractMemento`; caretaker-ul `ContractHistory`; `ContractComparer`. **Fișierele.** `RentCar.Modules.Contracts/Domain/RentalContract.cs`, `Domain/Versioning/ContractMemento.cs`, `ContractComparer.cs`, `Application/BookingEventsHandler.cs`.

```mermaid
classDiagram
    class RentalContract {
        +CreateMemento() ContractMemento
        +Amend(addendum)
    }
    class ContractMemento { <<immutable>> +Version +Content +ContentHash }
    RentalContract ..> ContractMemento : creează
    ContractHistory o--> ContractMemento : păstrează
    ContractComparer --> ContractMemento : compară
```

### Visitor — calcule pe arborele inspecției

**Problema.** Peste arborele Composite al inspecției se fac operații diferite — costul estimat al daunelor (din tarifele firmei), daunele noi față de predare, datele PDF-ului — fără a umple nodurile cu logica fiecăreia. **Clasele.** `IInspectionVisitor` (`VisitVehicle`, `VisitZone`, `VisitComponent`, `VisitDamage`), `DamageCostEstimationVisitor`, `NewDamageDetectionVisitor`, `InspectionReportVisitor`; nodurile au `Accept(visitor)` (dublu dispatch). **Fișierele.** `RentCar.Modules.Inspections/Domain/Tree/InspectionVisitors.cs`, `InspectionNodes.cs`.

```mermaid
classDiagram
    class IInspectionVisitor {
        <<interface>>
        +VisitVehicle(node)
        +VisitZone(node)
        +VisitComponent(node)
        +VisitDamage(node)
    }
    IInspectionVisitor <|.. DamageCostEstimationVisitor
    IInspectionVisitor <|.. NewDamageDetectionVisitor
    IInspectionVisitor <|.. InspectionReportVisitor
    IInspectionNode ..> IInspectionVisitor : Accept(visitor)
```

### Mediator — intrarea și ieșirea mașinii din service

**Problema.** Când o mașină intră în service trebuie coordonați trei „colegi”: Fleet (InService), rezervările afectate (mutate pe altă mașină prin Booking), clienții fără alternativă (notificați). Colegii nu trebuie să se cunoască între ei. **Clasele.** `IMaintenanceMediator` / `MaintenanceMediator`; colegii `FleetAvailabilityColleague`, `BookingsColleague`, `ClientNotificationColleague` (bază `MaintenanceColleague`, `NotifyAsync`). **Fișierele.** `RentCar.Modules.Maintenance/Application/Mediation/MaintenanceMediator.cs`.

```mermaid
classDiagram
    class IMaintenanceMediator {
        <<interface>>
        +VehicleEnteringServiceAsync(entry)
        +VehicleLeavingServiceAsync(exit)
    }
    IMaintenanceMediator <|.. MaintenanceMediator
    class MaintenanceColleague { <<abstract>> #Mediator }
    MaintenanceColleague <|-- FleetAvailabilityColleague
    MaintenanceColleague <|-- BookingsColleague
    MaintenanceColleague <|-- ClientNotificationColleague
    MaintenanceMediator o--> FleetAvailabilityColleague
    MaintenanceMediator o--> BookingsColleague
    MaintenanceMediator o--> ClientNotificationColleague
    MaintenanceColleague --> IMaintenanceMediator : NotifyAsync
```

### Iterator — nefolosit

Parcurgerile (flota, coada ordinelor de lucru, arborii) sunt acoperite de colecțiile .NET (`IEnumerable<T>`, LINQ) și de Composite / Visitor; un iterator propriu nu ar fi adăugat nimic.
