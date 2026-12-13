
namespace Hestia.Modules.Finance.Contracts;

public class FlowRuleOutputDto
{
    public Guid Id { get; set; }
    public required string Keyword { get; set; }
    public Flow Flow { get; set; }
}
