using System.ComponentModel.DataAnnotations;

namespace Hestia.Modules.Finance.Contracts;

/// <summary>Marks a transfer with no other side as checked, or takes the mark off.</summary>
public class TransferCheckInputDto
{
    /// <summary>True: it has no other side in Hestia, and that is right. False: list it again.</summary>
    [Required]
    public bool? Checked { get; set; }
}
