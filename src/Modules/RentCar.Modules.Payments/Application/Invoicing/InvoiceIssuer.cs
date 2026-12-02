using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RentCar.Modules.Payments.Domain.Invoicing;
using RentCar.Shared.Events;
using RentCar.Shared.Results;
using RentCar.Shared.Time;

namespace RentCar.Modules.Payments.Application.Invoicing;

/// <summary>Invoice numbers per company and year: PREFIX-2026-000123.</summary>
public sealed class InvoiceNumberGenerator(IPaymentsRepository repository)
{
    public async Task<(string Number, int Sequence)> NextAsync(Guid partnerId, string companyName, int year, CancellationToken cancellationToken)
    {
        var sequence = await repository.GetSequenceAsync(partnerId, year, cancellationToken);
        if (sequence is null)
        {
            sequence = new InvoiceSequence(partnerId, year, InvoiceSequence.PrefixFrom(companyName));
            repository.Add(sequence);
        }

        return sequence.Next();
    }
}

/// <summary>
/// Issues invoices from Booking's events (delivered by the outbox, possibly twice → every method is idempotent).
/// Corporate clients with monthly billing get no per-booking invoice: their amounts wait for the monthly one.
/// </summary>
public sealed class InvoiceIssuer(
    IPaymentsRepository repository,
    InvoiceNumberGenerator numbers,
    InvoiceDirector director,
    IPartnerDirectory partners,
    ICustomerDirectory customers,
    IClock clock,
    IOptions<PaymentsOptions> options,
    ILogger<InvoiceIssuer> logger)
{
    public async Task IssueForCompletedRentalAsync(BookingRentalCompletedIntegrationEvent e, CancellationToken cancellationToken)
    {
        var customer = await customers.GetCustomerAsync(e.CustomerId, cancellationToken);
        var lines = (e.PriceLines ?? []).Select(l => new InvoiceItem(l.Description, l.Amount)).ToList();
        var fees = (e.Fees ?? []).Select(f => new InvoiceItem(f.Description, f.Amount)).ToList();

        if (await MonthlyAccountAsync(customer, cancellationToken) is { } accountId)
        {
            await AddBillableAsync(e.PartnerId, accountId, e.CustomerId, e.BookingId, "Rental", lines, e.Currency, e.OccurredOnUtc, cancellationToken);
            await AddBillableAsync(e.PartnerId, accountId, e.CustomerId, e.BookingId, "ReturnFees", fees, e.Currency, e.OccurredOnUtc, cancellationToken);
            return;
        }

        var from = DateOnly.FromDateTime(clock.ToLocal(e.PickupAt));
        var to = DateOnly.FromDateTime(clock.ToLocal(e.ReturnAt));

        if (lines.Count > 0 && !await repository.InvoiceExistsAsync(e.BookingId, InvoiceType.Rental, cancellationToken))
        {
            await IssueAsync(e.PartnerId, customer, e.CustomerId, e.Currency,
                header => director.BuildRentalInvoice(header, e.BookingId, from, to, lines), cancellationToken);
        }

        if (fees.Count > 0 && !await repository.InvoiceExistsAsync(e.BookingId, InvoiceType.ReturnFees, cancellationToken))
        {
            await IssueAsync(e.PartnerId, customer, e.CustomerId, e.Currency,
                header => director.BuildReturnFeesInvoice(header, e.BookingId, fees), cancellationToken);
        }
    }

    public async Task IssueForPenaltyAsync(BookingPenaltyChargedIntegrationEvent e, CancellationToken cancellationToken)
    {
        var customer = await customers.GetCustomerAsync(e.CustomerId, cancellationToken);
        if (await MonthlyAccountAsync(customer, cancellationToken) is { } accountId)
        {
            await AddBillableAsync(e.PartnerId, accountId, e.CustomerId, e.BookingId, "Penalty", [new InvoiceItem(e.Description, e.Amount)], e.Currency, e.OccurredOnUtc, cancellationToken);
            return;
        }

        if (!await repository.InvoiceExistsAsync(e.BookingId, InvoiceType.Penalty, cancellationToken))
        {
            await IssueAsync(e.PartnerId, customer, e.CustomerId, e.Currency,
                header => director.BuildPenaltyInvoice(header, e.BookingId, e.Description, e.Amount), cancellationToken);
        }
    }

    /// <summary>A damage approved after the booking was closed: a separate invoice (or a billable item for monthly B2B). Idempotent per case.</summary>
    public async Task IssueForLateDamageAsync(LateDamageChargeApprovedIntegrationEvent e, CancellationToken cancellationToken)
    {
        var customer = await customers.GetCustomerAsync(e.CustomerId, cancellationToken);
        if (await MonthlyAccountAsync(customer, cancellationToken) is { } accountId)
        {
            await AddBillableAsync(e.PartnerId, accountId, e.CustomerId, e.BookingId, $"LD-{e.DamageCaseId.ToString("N")[..8]}",
                [new InvoiceItem($"Daună constatată după returnare – {e.Description}", e.Amount)], e.Currency, e.OccurredOnUtc, cancellationToken);
            return;
        }

        if (!await repository.InvoiceExistsForSourceAsync(InvoiceDirector.LateDamageReference(e.DamageCaseId), cancellationToken))
        {
            await IssueAsync(e.PartnerId, customer, e.CustomerId, e.Currency,
                header => director.BuildLateDamageInvoice(header, e.BookingId, e.DamageCaseId, e.Description, e.Amount), cancellationToken);
        }
    }

    /// <summary>Monthly invoices of corporate clients for a local (Chisinau) calendar month. Idempotent.</summary>
    public async Task<int> IssueMonthlyB2BAsync(int year, int month, CancellationToken cancellationToken)
    {
        var from = new DateOnly(year, month, 1);
        var to = from.AddMonths(1).AddDays(-1);
        var fromUtc = clock.ToUtc(from.ToDateTime(TimeOnly.MinValue));
        var toUtc = clock.ToUtc(from.AddMonths(1).ToDateTime(TimeOnly.MinValue));

        var items = await repository.ListUnbilledItemsAsync(fromUtc, toUtc, cancellationToken);
        var issued = 0;

        foreach (var group in items.GroupBy(i => (i.PartnerId, i.CorporateAccountId)))
        {
            if (await repository.MonthlyInvoiceExistsAsync(group.Key.PartnerId, group.Key.CorporateAccountId, from, cancellationToken))
            {
                continue;
            }

            var account = await customers.GetCorporateAccountAsync(group.Key.CorporateAccountId, cancellationToken);
            if (account is null)
            {
                logger.LogWarning("Monthly invoice skipped: corporate account {AccountId} not found.", group.Key.CorporateAccountId);
                continue;
            }

            var buyer = new InvoiceParty(account.CompanyName, account.Idno, account.BillingAddress, account.BillingEmail);
            var lines = group.OrderBy(i => i.OccurredAt).ThenBy(i => i.LineNo).Select(i => (i.BookingId, new InvoiceItem(i.Description, i.Amount))).ToList();

            var invoice = await BuildAsync(group.Key.PartnerId, buyer, null, account.Id, group.First().Currency,
                header => director.BuildMonthlyB2BInvoice(header, from, to, account.FrameworkContractNumber, lines), cancellationToken);
            if (invoice is null) continue;

            foreach (var item in group) item.MarkBilled(invoice.Id);
            await SaveOrThrowAsync($"monthly invoice {account.CompanyName} {month:00}.{year}", cancellationToken);
            issued++;
        }

        return issued;
    }

    private async Task<Guid?> MonthlyAccountAsync(CustomerInfo? customer, CancellationToken cancellationToken)
    {
        if (customer is not { IsCorporate: true, CorporateAccountId: { } accountId }) return null;

        var account = await customers.GetCorporateAccountAsync(accountId, cancellationToken);
        return account is { MonthlyBilling: true } ? accountId : null;
    }

    private async Task AddBillableAsync(Guid partnerId, Guid accountId, Guid customerId, Guid bookingId, string source,
        IReadOnlyList<InvoiceItem> items, string currency, DateTime occurredAt, CancellationToken cancellationToken)
    {
        if (items.Count == 0 || await repository.BillableItemsExistAsync(bookingId, source, cancellationToken)) return;

        for (var i = 0; i < items.Count; i++)
        {
            repository.Add(new BillableItem(partnerId, accountId, customerId, bookingId, source, i, items[i].Description, items[i].Amount, currency, occurredAt));
        }

        await SaveOrThrowAsync($"billable items of booking {bookingId}", cancellationToken);
    }

    private async Task IssueAsync(Guid partnerId, CustomerInfo? customer, Guid customerId, string currency, Func<InvoiceHeader, Result<Invoice>> build, CancellationToken cancellationToken)
    {
        var buyer = new InvoiceParty(customer?.FullName ?? "Client", null, null, customer?.Email);
        var invoice = await BuildAsync(partnerId, buyer, customerId, null, currency, build, cancellationToken);
        if (invoice is not null)
        {
            await SaveOrThrowAsync($"invoice {invoice.Number}", cancellationToken);
            logger.LogInformation("Issued {Type} invoice {Number}: {Total} {Currency}.", invoice.Type, invoice.Number, invoice.TotalGross, invoice.Currency);
        }
    }

    private async Task<Invoice?> BuildAsync(Guid partnerId, InvoiceParty buyer, Guid? customerId, Guid? corporateAccountId, string currency,
        Func<InvoiceHeader, Result<Invoice>> build, CancellationToken cancellationToken)
    {
        var partner = await partners.GetPartnerAsync(partnerId, cancellationToken);
        if (partner is null)
        {
            logger.LogWarning("Invoice skipped: partner {PartnerId} not found.", partnerId);
            return null;
        }

        var issueDate = clock.Today;
        var (number, sequence) = await numbers.NextAsync(partnerId, partner.Name, issueDate.Year, cancellationToken);
        var vat = options.Value.Vat;
        var header = new InvoiceHeader(partnerId, new InvoiceParty(partner.Name, partner.Idno, null, partner.ContactEmail), buyer,
            number, issueDate.Year, sequence, clock.UtcNow, issueDate, currency, vat.RatePercent, vat.PricesIncludeVat, customerId, corporateAccountId);

        var invoice = build(header);
        if (invoice.IsFailure)
        {
            logger.LogWarning("Invoice not built for partner {PartnerId}: {Error}", partnerId, invoice.Error.Message);
            return null;
        }

        repository.Add(invoice.Value);
        return invoice.Value;
    }

    /// <summary>Throws so the outbox retries (e.g. two invoices took the same number concurrently).</summary>
    private async Task SaveOrThrowAsync(string what, CancellationToken cancellationToken)
    {
        var saved = await repository.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure) throw new InvalidOperationException($"Saving {what} failed: {saved.Error.Message}");
    }
}

/// <summary>Booking → Payments, through Booking's outbox.</summary>
internal sealed class BillingEventsHandler(InvoiceIssuer issuer) :
    IDomainEventHandler<BookingRentalCompletedIntegrationEvent>,
    IDomainEventHandler<BookingPenaltyChargedIntegrationEvent>,
    IDomainEventHandler<LateDamageChargeApprovedIntegrationEvent>
{
    public Task HandleAsync(LateDamageChargeApprovedIntegrationEvent domainEvent, CancellationToken cancellationToken = default) =>
        issuer.IssueForLateDamageAsync(domainEvent, cancellationToken);

    public Task HandleAsync(BookingRentalCompletedIntegrationEvent domainEvent, CancellationToken cancellationToken = default) =>
        issuer.IssueForCompletedRentalAsync(domainEvent, cancellationToken);

    public Task HandleAsync(BookingPenaltyChargedIntegrationEvent domainEvent, CancellationToken cancellationToken = default) =>
        issuer.IssueForPenaltyAsync(domainEvent, cancellationToken);
}

public interface IInvoicePdfRenderer
{
    byte[] Render(Invoice invoice);
}
