namespace Hestia.Modules.Finance.Contracts;

public class TransactionLinkInputDto
{
    public Guid TransactionId { get; set; }
    public Guid BudgetId { get; set; }
}