using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RentCar.Modules.Contracts.Domain;
using RentCar.Shared.Events;
using RentCar.Shared.Files;
using RentCar.Shared.Results;
using RentCar.Shared.Time;

namespace RentCar.Modules.Contracts.Application;

/// <summary>The contract as a PDF (with the drawn signatures and the addenda) and its delivery by e-mail.</summary>
public sealed class ContractDocumentService(
    IContractPdfRenderer renderer,
    IFileStorage files,
    INotificationSender notifications,
    IClock clock,
    ILogger<ContractDocumentService> logger)
{
    public async Task<ContractPdf> RenderAsync(RentalContract contract, CancellationToken cancellationToken = default)
    {
        var images = new Dictionary<Guid, byte[]>();
        foreach (var signature in contract.Signatures.Where(s => s.ImageKey is not null))
        {
            if (await files.ReadAsync(signature.ImageKey!, cancellationToken) is { } bytes)
            {
                images[signature.Id] = bytes;
            }
            else
            {
                logger.LogWarning("Signature image {Key} of contract {Number} is missing from storage", signature.ImageKey, contract.Number);
            }
        }

        var content = renderer.Render(new ContractPdfModel(contract, images, clock.TimeZone));
        return new ContractPdf($"{contract.Number}-v{contract.CurrentVersion}.pdf", content);
    }

    public async Task<Result<ContractSentDto>> SendByEmailAsync(RentalContract contract, CancellationToken cancellationToken = default)
    {
        var pdf = await RenderAsync(contract, cancellationToken);
        var to = contract.Terms.Customer.Email;
        var sent = await notifications.SendAsync(new NotificationMessage(
            NotificationChannel.Email, to,
            $"Contractul de închiriere {contract.Number}",
            $"Bună ziua, {contract.Terms.Customer.FullName}! Atașat găsiți contractul {contract.Number} (versiunea {contract.CurrentVersion}, stare: {contract.Status}) încheiat cu {contract.Terms.Company.Name}.",
            contract.CustomerId,
            [new NotificationAttachment(pdf.FileName, "application/pdf", pdf.Content)], NotificationTopics.ContractSigned), cancellationToken);

        return sent.IsFailure ? ContractErrors.NotificationFailed(sent.Error.Message) : new ContractSentDto(contract.Id, to);
    }
}

/// <summary>Contract or addendum fully signed → the client receives the PDF (in-process, after the commit).</summary>
public sealed class ContractSignedEmailHandler(
    IContractsRepository repository,
    ContractDocumentService documents,
    IOptions<ContractsOptions> options,
    ILogger<ContractSignedEmailHandler> logger) : IDomainEventHandler<ContractDocumentSignedDomainEvent>
{
    public async Task HandleAsync(ContractDocumentSignedDomainEvent e, CancellationToken cancellationToken = default)
    {
        if (!options.Value.EmailWhenSigned) return;

        var contract = await repository.GetAsync(e.ContractId, cancellationToken);
        if (contract is null) return;

        var sent = await documents.SendByEmailAsync(contract, cancellationToken);
        if (sent.IsFailure)
        {
            // The signature is already committed; the client can still download the PDF or ask for it again.
            logger.LogWarning("Signed contract {Number} could not be e-mailed: {Error}", contract.Number, sent.Error.Message);
        }
    }
}
