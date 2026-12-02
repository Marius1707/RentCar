using System.Text.RegularExpressions;

namespace RentCar.Modules.Notifications.Domain;

public sealed record MessageTemplate(string Subject, string Body);

public sealed record RenderedMessage(string Subject, string Body, string Language);

/// <summary>
/// Message templates per topic, audience and language (ro, ru, en), with {{Placeholder}}s filled from the event data.
/// A missing language falls back to Romanian; a missing value becomes empty.
/// </summary>
public static partial class TemplateCatalog
{
    public static readonly IReadOnlyList<string> Languages = ["ro", "ru", "en"];

    private static readonly IReadOnlyDictionary<(string Topic, Audience Audience, string Language), MessageTemplate> Templates = Build();

    public static bool Exists(string topic, Audience audience) => Templates.ContainsKey((topic, audience, "ro"));

    public static RenderedMessage Render(string topic, Audience audience, string? language, IReadOnlyDictionary<string, string> data)
    {
        var lang = language is not null && Languages.Contains(language) ? language : "ro";
        if (!Templates.TryGetValue((topic, audience, lang), out var template))
        {
            lang = "ro";
            template = Templates.TryGetValue((topic, audience, lang), out var ro)
                ? ro
                : throw new InvalidOperationException($"No template for {topic} ({audience}).");
        }

        var values = Localize(topic, lang, data);
        return new RenderedMessage(Fill(template.Subject, values), Fill(template.Body, values), lang);
    }

    /// <summary>Values whose wording depends on the language (computed from the raw event data).</summary>
    private static IReadOnlyDictionary<string, string> Localize(string topic, string lang, IReadOnlyDictionary<string, string> data)
    {
        string Pick(string ro, string ru, string en) => lang switch { "ru" => ru, "en" => en, _ => ro };
        bool Flag(string key) => data.TryGetValue(key, out var v) && v == "true";

        var extra = new Dictionary<string, string>();
        switch (topic)
        {
            case NotificationTopics.DocumentExpiring:
                var days = data.GetValueOrDefault("DaysLeft", "?");
                extra["ExpiryText"] = Flag("Expired")
                    ? Pick(Flag("Mandatory") ? "a EXPIRAT — vehiculul nu mai poate fi închiriat" : "a EXPIRAT",
                        Flag("Mandatory") ? "ИСТЁК — автомобиль нельзя сдавать в аренду" : "ИСТЁК",
                        Flag("Mandatory") ? "has EXPIRED — the car cannot be rented" : "has EXPIRED")
                    : Pick($"expiră în {days} zile", $"истекает через {days} дн.", $"expires in {days} days");
                break;
            case NotificationTopics.ServiceDue:
                extra["StatusText"] = data.GetValueOrDefault("Status") == "Overdue" ? Pick("depășită", "просрочено", "overdue") : Pick("scadentă", "скоро", "due soon");
                break;
            case NotificationTopics.NewDamage:
                extra["Severe"] = Flag("HasSevere")
                    ? Pick(" (inclusiv daune grave — vehiculul e scos din circulație)", " (включая серьёзные — автомобиль выведен из эксплуатации)", " (including severe damage — the car is out of service)")
                    : string.Empty;
                break;
            case NotificationTopics.DamageCaseOpened:
                extra["Late"] = Flag("IsLate")
                    ? Pick(" — daună găsită după închidere, facturată separat", " — повреждение найдено после закрытия, выставляется отдельно", " — found after closing, invoiced separately")
                    : string.Empty;
                break;
        }

        if (extra.Count == 0) return data;
        foreach (var (key, value) in data) extra.TryAdd(key, value);
        return extra;
    }

    public static string Fill(string text, IReadOnlyDictionary<string, string> data) =>
        Placeholder().Replace(text, m => data.TryGetValue(m.Groups[1].Value, out var value) ? value : string.Empty);

    [GeneratedRegex(@"\{\{\s*([A-Za-z]+)\s*\}\}")]
    private static partial Regex Placeholder();

    private static Dictionary<(string, Audience, string), MessageTemplate> Build()
    {
        var t = new Dictionary<(string, Audience, string), MessageTemplate>();

        void Client(string topic, (string S, string B) ro, (string S, string B) ru, (string S, string B) en)
        {
            t[(topic, Audience.Client, "ro")] = new(ro.S, ro.B);
            t[(topic, Audience.Client, "ru")] = new(ru.S, ru.B);
            t[(topic, Audience.Client, "en")] = new(en.S, en.B);
        }

        void Staff(string topic, (string S, string B) ro, (string S, string B) ru, (string S, string B) en)
        {
            t[(topic, Audience.Staff, "ro")] = new(ro.S, ro.B);
            t[(topic, Audience.Staff, "ru")] = new(ru.S, ru.B);
            t[(topic, Audience.Staff, "en")] = new(en.S, en.B);
        }

        // ---- Client ----
        Client(NotificationTopics.BookingHeld,
            ("Rezervarea {{Booking}} așteaptă plata", "Bună ziua, {{Name}}! Am rezervat pentru dvs. {{Vehicle}} ({{PickupAt}} – {{ReturnAt}}). Achitați {{Total}} {{Currency}} în 15 minute pentru a o păstra."),
            ("Бронирование {{Booking}} ожидает оплаты", "Здравствуйте, {{Name}}! Мы зарезервировали для вас {{Vehicle}} ({{PickupAt}} – {{ReturnAt}}). Оплатите {{Total}} {{Currency}} в течение 15 минут, чтобы сохранить бронь."),
            ("Booking {{Booking}} is waiting for payment", "Hello {{Name}}! We are holding {{Vehicle}} for you ({{PickupAt}} – {{ReturnAt}}). Pay {{Total}} {{Currency}} within 15 minutes to keep it."));
        Client(NotificationTopics.BookingPaid,
            ("Plata pentru rezervarea {{Booking}} a fost primită", "Bună ziua, {{Name}}! Am primit plata de {{Total}} {{Currency}} pentru {{Vehicle}}. Rezervarea așteaptă confirmarea companiei {{Company}}."),
            ("Оплата бронирования {{Booking}} получена", "Здравствуйте, {{Name}}! Мы получили оплату {{Total}} {{Currency}} за {{Vehicle}}. Бронирование ожидает подтверждения компании {{Company}}."),
            ("Payment received for booking {{Booking}}", "Hello {{Name}}! We received {{Total}} {{Currency}} for {{Vehicle}}. The booking is waiting for {{Company}} to confirm it."));
        Client(NotificationTopics.BookingConfirmed,
            ("Rezervarea {{Booking}} este confirmată", "Bună ziua, {{Name}}! {{Company}} a confirmat rezervarea: {{Vehicle}}, predare la {{PickupAt}}, returnare la {{ReturnAt}}."),
            ("Бронирование {{Booking}} подтверждено", "Здравствуйте, {{Name}}! {{Company}} подтвердила бронирование: {{Vehicle}}, выдача {{PickupAt}}, возврат {{ReturnAt}}."),
            ("Booking {{Booking}} is confirmed", "Hello {{Name}}! {{Company}} confirmed your booking: {{Vehicle}}, pickup {{PickupAt}}, return {{ReturnAt}}."));
        Client(NotificationTopics.BookingRejected,
            ("Rezervarea {{Booking}} a fost respinsă", "Bună ziua, {{Name}}! Din păcate, {{Company}} nu poate onora rezervarea ({{Reason}}). Suma plătită vă va fi restituită."),
            ("Бронирование {{Booking}} отклонено", "Здравствуйте, {{Name}}! К сожалению, {{Company}} не может выполнить бронирование ({{Reason}}). Оплаченная сумма будет возвращена."),
            ("Booking {{Booking}} was rejected", "Hello {{Name}}! Unfortunately {{Company}} cannot honour the booking ({{Reason}}). The amount paid will be refunded."));
        Client(NotificationTopics.BookingCancelled,
            ("Rezervarea {{Booking}} a fost anulată", "Bună ziua, {{Name}}! Rezervarea pentru {{Vehicle}} ({{PickupAt}}) a fost anulată. {{Reason}}"),
            ("Бронирование {{Booking}} отменено", "Здравствуйте, {{Name}}! Бронирование {{Vehicle}} ({{PickupAt}}) отменено. {{Reason}}"),
            ("Booking {{Booking}} was cancelled", "Hello {{Name}}! Your booking of {{Vehicle}} ({{PickupAt}}) was cancelled. {{Reason}}"));
        Client(NotificationTopics.BookingNoShow,
            ("Neprezentare la rezervarea {{Booking}}", "Bună ziua, {{Name}}! Nu v-ați prezentat la predarea vehiculului {{Vehicle}} ({{PickupAt}}). Rezervarea a fost închisă conform politicii companiei."),
            ("Неявка по бронированию {{Booking}}", "Здравствуйте, {{Name}}! Вы не пришли за {{Vehicle}} ({{PickupAt}}). Бронирование закрыто согласно правилам компании."),
            ("No-show for booking {{Booking}}", "Hello {{Name}}! You did not show up to collect {{Vehicle}} ({{PickupAt}}). The booking was closed under the company's policy."));
        Client(NotificationTopics.BookingExpired,
            ("Rezervarea {{Booking}} a expirat", "Bună ziua, {{Name}}! Rezervarea pentru {{Vehicle}} nu a fost plătită în 15 minute și a expirat."),
            ("Бронирование {{Booking}} истекло", "Здравствуйте, {{Name}}! Бронирование {{Vehicle}} не было оплачено в течение 15 минут и истекло."),
            ("Booking {{Booking}} expired", "Hello {{Name}}! The booking of {{Vehicle}} was not paid within 15 minutes and expired."));
        Client(NotificationTopics.BookingExtended,
            ("Rezervarea {{Booking}} a fost modificată", "Bună ziua, {{Name}}! Noua dată de returnare este {{ReturnAt}}; prețul total este {{Total}} {{Currency}}. Semnați actul adițional din aplicație."),
            ("Бронирование {{Booking}} изменено", "Здравствуйте, {{Name}}! Новая дата возврата — {{ReturnAt}}; общая стоимость {{Total}} {{Currency}}. Подпишите дополнительное соглашение в приложении."),
            ("Booking {{Booking}} was changed", "Hello {{Name}}! The new return time is {{ReturnAt}}; the total price is {{Total}} {{Currency}}. Please sign the addendum in the app."));
        Client(NotificationTopics.VehicleReassigned,
            ("Alt vehicul pentru rezervarea {{Booking}}", "Bună ziua, {{Name}}! Pentru rezervarea din {{PickupAt}} veți primi {{Vehicle}} (aceeași clasă), în locul vehiculului inițial."),
            ("Другой автомобиль для бронирования {{Booking}}", "Здравствуйте, {{Name}}! По бронированию на {{PickupAt}} вы получите {{Vehicle}} (того же класса) вместо первоначального автомобиля."),
            ("Another car for booking {{Booking}}", "Hello {{Name}}! For your booking on {{PickupAt}} you will get {{Vehicle}} (same class) instead of the original car."));
        Client(NotificationTopics.ContractToSign,
            ("Documentul {{Document}} așteaptă semnătura dvs.", "Bună ziua, {{Name}}! Documentul {{Document}} pentru rezervarea {{Booking}} este gata. Îl puteți citi și semna în aplicație (cod OTP)."),
            ("Документ {{Document}} ожидает вашей подписи", "Здравствуйте, {{Name}}! Документ {{Document}} по бронированию {{Booking}} готов. Прочитайте и подпишите его в приложении (код OTP)."),
            ("Document {{Document}} is waiting for your signature", "Hello {{Name}}! Document {{Document}} for booking {{Booking}} is ready. Read and sign it in the app (OTP code)."));
        Client(NotificationTopics.InvoiceIssued,
            ("Factura {{Number}}", "Bună ziua, {{Name}}! A fost emisă factura {{Number}} ({{InvoiceType}}): {{Total}} {{Currency}}. O găsiți în aplicație, la „Facturile mele”."),
            ("Счёт {{Number}}", "Здравствуйте, {{Name}}! Выставлен счёт {{Number}} ({{InvoiceType}}): {{Total}} {{Currency}}. Он доступен в приложении в разделе «Мои счета»."),
            ("Invoice {{Number}}", "Hello {{Name}}! Invoice {{Number}} ({{InvoiceType}}) was issued: {{Total}} {{Currency}}. You can find it in the app under “My invoices”."));
        Client(NotificationTopics.DepositReleased,
            ("Garanția pentru rezervarea {{Booking}} a fost eliberată", "Bună ziua, {{Name}}! Am eliberat garanția: {{Amount}} {{Currency}} (reținut: {{Captured}} {{Currency}})."),
            ("Залог по бронированию {{Booking}} разблокирован", "Здравствуйте, {{Name}}! Залог разблокирован: {{Amount}} {{Currency}} (удержано: {{Captured}} {{Currency}})."),
            ("Deposit released for booking {{Booking}}", "Hello {{Name}}! We released your deposit: {{Amount}} {{Currency}} (kept: {{Captured}} {{Currency}})."));
        Client(NotificationTopics.PickupReminder24h,
            ("Mâine vă așteaptă {{Vehicle}}", "Bună ziua, {{Name}}! Vă reamintim: predarea vehiculului {{Vehicle}} este la {{PickupAt}}, la {{Company}}. Aveți nevoie de permis și buletin."),
            ("Завтра вас ждёт {{Vehicle}}", "Здравствуйте, {{Name}}! Напоминаем: выдача {{Vehicle}} — {{PickupAt}}, в {{Company}}. Возьмите права и паспорт."),
            ("{{Vehicle}} is waiting for you tomorrow", "Hello {{Name}}! A reminder: you pick up {{Vehicle}} at {{PickupAt}} from {{Company}}. Bring your driving licence and ID."));
        Client(NotificationTopics.PickupReminder2h,
            ("Predarea vehiculului în curând", "{{Name}}, predarea vehiculului {{Vehicle}} este la {{PickupAt}}. Vă așteptăm!"),
            ("Скоро выдача автомобиля", "{{Name}}, выдача {{Vehicle}} в {{PickupAt}}. Ждём вас!"),
            ("Pickup soon", "{{Name}}, your pickup of {{Vehicle}} is at {{PickupAt}}. See you soon!"));
        Client(NotificationTopics.LateReturn,
            ("Întârziere la returnarea vehiculului", "{{Name}}, returnarea vehiculului {{Vehicle}} era programată la {{ReturnAt}}. Fiecare oră de întârziere se taxează; contactați {{Company}} dacă aveți nevoie de prelungire."),
            ("Опоздание с возвратом автомобиля", "{{Name}}, возврат {{Vehicle}} был запланирован на {{ReturnAt}}. Каждый час опоздания оплачивается; свяжитесь с {{Company}}, если нужно продление."),
            ("Late return", "{{Name}}, {{Vehicle}} was due back at {{ReturnAt}}. Every late hour is charged; contact {{Company}} if you need an extension."));

        // ---- Staff (operators, mechanics, admins) ----
        Staff(NotificationTopics.BookingToConfirm,
            ("Rezervare de confirmat: {{Booking}}", "Rezervarea {{Booking}} ({{Vehicle}}, {{PickupAt}} – {{ReturnAt}}, {{Total}} {{Currency}}) este plătită și așteaptă confirmarea."),
            ("Бронирование на подтверждение: {{Booking}}", "Бронирование {{Booking}} ({{Vehicle}}, {{PickupAt}} – {{ReturnAt}}, {{Total}} {{Currency}}) оплачено и ожидает подтверждения."),
            ("Booking to confirm: {{Booking}}", "Booking {{Booking}} ({{Vehicle}}, {{PickupAt}} – {{ReturnAt}}, {{Total}} {{Currency}}) is paid and waiting for confirmation."));
        Staff(NotificationTopics.BookingCancelled,
            ("Rezervare anulată: {{Booking}}", "Rezervarea {{Booking}} ({{Vehicle}}, {{PickupAt}}) a fost anulată. {{Reason}}"),
            ("Бронирование отменено: {{Booking}}", "Бронирование {{Booking}} ({{Vehicle}}, {{PickupAt}}) отменено. {{Reason}}"),
            ("Booking cancelled: {{Booking}}", "Booking {{Booking}} ({{Vehicle}}, {{PickupAt}}) was cancelled. {{Reason}}"));
        Staff(NotificationTopics.BookingNoShow,
            ("Neprezentare: {{Booking}}", "Clientul nu s-a prezentat pentru {{Vehicle}} ({{PickupAt}}); vehiculul este eliberat."),
            ("Неявка: {{Booking}}", "Клиент не пришёл за {{Vehicle}} ({{PickupAt}}); автомобиль освобождён."),
            ("No-show: {{Booking}}", "The client did not collect {{Vehicle}} ({{PickupAt}}); the car is free again."));
        Staff(NotificationTopics.LateReturn,
            ("Întârziere la returnare: {{Booking}}", "{{Vehicle}} trebuia returnat la {{ReturnAt}} de {{Customer}}; nu a fost returnat încă."),
            ("Опоздание с возвратом: {{Booking}}", "{{Vehicle}} должен был быть возвращён {{ReturnAt}} клиентом {{Customer}}; автомобиль ещё не возвращён."),
            ("Late return: {{Booking}}", "{{Vehicle}} was due back at {{ReturnAt}} from {{Customer}}; it has not been returned yet."));
        Staff(NotificationTopics.NewDamage,
            ("Daune noi la returnare: {{Vehicle}}", "Inspecția de returnare a găsit {{Count}} daune noi la {{Vehicle}}{{Severe}}. Cazurile de daună așteaptă estimarea."),
            ("Новые повреждения при возврате: {{Vehicle}}", "Осмотр при возврате выявил {{Count}} новых повреждений у {{Vehicle}}{{Severe}}. Дела о повреждениях ожидают оценки."),
            ("New damage at return: {{Vehicle}}", "The return inspection found {{Count}} new damage(s) on {{Vehicle}}{{Severe}}. The damage cases are waiting for an estimate."));
        Staff(NotificationTopics.DamageCaseOpened,
            ("Caz de daună de estimat", "{{Vehicle}}: {{Description}} (gravitate {{Severity}}/5). Cost sugerat {{Amount}} {{Currency}}{{Late}}."),
            ("Дело о повреждении на оценку", "{{Vehicle}}: {{Description}} (тяжесть {{Severity}}/5). Предлагаемая стоимость {{Amount}} {{Currency}}{{Late}}."),
            ("Damage case to estimate", "{{Vehicle}}: {{Description}} (severity {{Severity}}/5). Suggested cost {{Amount}} {{Currency}}{{Late}}."));
        Staff(NotificationTopics.DamageCaseEstimated,
            ("Caz de daună de aprobat", "{{Vehicle}}: {{Description}} — mecanicul a estimat {{Amount}} {{Currency}}. Aprobați sau anulați taxa."),
            ("Дело о повреждении на утверждение", "{{Vehicle}}: {{Description}} — механик оценил {{Amount}} {{Currency}}. Утвердите или отмените сбор."),
            ("Damage case to approve", "{{Vehicle}}: {{Description}} — the mechanic estimated {{Amount}} {{Currency}}. Approve or waive the charge."));
        Staff(NotificationTopics.DocumentExpiring,
            ("Document {{DocumentType}}: {{RegistrationNumber}}", "{{RegistrationNumber}}: {{DocumentType}} {{DocumentNumber}} {{ExpiryText}} ({{ExpiresOn}})."),
            ("Документ {{DocumentType}}: {{RegistrationNumber}}", "{{RegistrationNumber}}: {{DocumentType}} {{DocumentNumber}} {{ExpiryText}} ({{ExpiresOn}})."),
            ("Document {{DocumentType}}: {{RegistrationNumber}}", "{{RegistrationNumber}}: {{DocumentType}} {{DocumentNumber}} {{ExpiryText}} ({{ExpiresOn}})."));
        Staff(NotificationTopics.ServiceDue,
            ("Revizie {{StatusText}}: {{RegistrationNumber}}", "{{Vehicle}} ({{RegistrationNumber}}, {{Mileage}} km): {{Task}} — {{KmLeft}} km / {{DaysLeft}} zile rămase (scadență {{DueAtKm}} km sau {{DueOn}})."),
            ("ТО {{StatusText}}: {{RegistrationNumber}}", "{{Vehicle}} ({{RegistrationNumber}}, {{Mileage}} км): {{Task}} — осталось {{KmLeft}} км / {{DaysLeft}} дн. (срок {{DueAtKm}} км или {{DueOn}})."),
            ("Service {{StatusText}}: {{RegistrationNumber}}", "{{Vehicle}} ({{RegistrationNumber}}, {{Mileage}} km): {{Task}} — {{KmLeft}} km / {{DaysLeft}} days left (due at {{DueAtKm}} km or {{DueOn}})."));
        Staff(NotificationTopics.WorkOrderClosed,
            ("Lucrare închisă: {{Number}}", "{{Number}} ({{Title}}) pentru {{Vehicle}} este închisă; cost {{Total}} {{Currency}}. Vehiculul revine în flotă."),
            ("Заказ-наряд закрыт: {{Number}}", "{{Number}} ({{Title}}) для {{Vehicle}} закрыт; стоимость {{Total}} {{Currency}}. Автомобиль возвращается в парк."),
            ("Work order closed: {{Number}}", "{{Number}} ({{Title}}) for {{Vehicle}} is closed; cost {{Total}} {{Currency}}. The car is back in the fleet."));

        return t;
    }
}
