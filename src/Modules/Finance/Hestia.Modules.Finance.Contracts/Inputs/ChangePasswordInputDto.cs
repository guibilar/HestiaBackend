using System.ComponentModel.DataAnnotations;

namespace Hestia.Modules.Finance.Contracts;

public class ChangePasswordInputDto
{
    [Required]
    public required string CurrentPassword { get; set; }

    [Required]
    public required string NewPassword { get; set; }
}
