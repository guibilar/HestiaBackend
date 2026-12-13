namespace Hestia.Modules.Finance.Contracts;

public class CategoryRuleOutputDto
{
    public Guid Id { get; set; }
    public required string Keyword { get; set; }
    public required CategoryReferenceDto Category { get; set; }
    public int Position { get; set; }
}
