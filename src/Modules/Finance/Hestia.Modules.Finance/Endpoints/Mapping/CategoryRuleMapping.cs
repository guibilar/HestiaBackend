using Hestia.Modules.Finance.Application.Models;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Finance.Domain.Entities;

namespace Hestia.Modules.Finance.Endpoints;

public static class CategoryRuleMapping
{
    public static CategoryRuleOutputDto ToOutput(this CategoryRule rule)
    {
        return new CategoryRuleOutputDto { Id = rule.Id, Keyword = rule.Keyword, Category = rule.Category.ToReference(), Position = rule.Position };
    }

    public static CategoryRulePreviewDto ToOutput(this CategoryRulePreview preview)
    {
        return new CategoryRulePreviewDto { Count = preview.Count, Examples = preview.Examples };
    }
}
