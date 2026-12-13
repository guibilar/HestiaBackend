using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Finance.Domain.Entities;

namespace Hestia.Modules.Finance.Endpoints;

public static class FlowRuleMapping
{
    public static FlowRuleOutputDto ToOutput(this FlowRule rule)
    {
        return new FlowRuleOutputDto { Id = rule.Id, Keyword = rule.Keyword, Flow = rule.Flow };
    }
}
