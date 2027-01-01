using Hestia.Platform.Exceptions;
using Hestia.Platform.Text;

namespace Hestia.Modules.Home.Domain;

/// <summary>The details of an item that the user sets: checked and cleaned for a create and for a change.</summary>
public sealed record ItemDetails(
    string Name,
    Guid? RoomId,
    string? Category,
    string? Brand,
    string? Model,
    string? SerialNumber,
    int Quantity,
    DateOnly? PurchasedOn,
    decimal? PurchasePrice,
    decimal? CurrentValue,
    DateOnly? WarrantyUntil,
    string? Notes,
    List<string> Tags)
{
    /// <summary>The tags, cleaned (<see cref="TagText.Normalize"/>).</summary>
    public static List<string> CleanTags(IEnumerable<string?>? tags) => TagText.Normalize(tags, "An item can have");

    /// <summary>The largest amount that the amount columns can keep (numeric(12,2)).</summary>
    public const decimal MaxAmount = 9_999_999_999.99m;

    /// <exception cref="InvalidInputException">A value cannot be used.</exception>
    public static ItemDetails Create(string? name, Guid? roomId, string? category, string? brand, string? model,
        string? serialNumber, int? quantity, DateOnly? purchasedOn, decimal? purchasePrice, decimal? currentValue,
        DateOnly? warrantyUntil, string? notes, IEnumerable<string?>? tags)
    {
        var cleanName = Text(name, "name", Item.MaxNameLength) ?? throw new InvalidInputException("name", "Enter a name.");
        var count = quantity ?? 1;
        if (count is < 1 or > Item.MaxQuantity)
        {
            throw new InvalidInputException("quantity", $"The quantity must be from 1 to {Item.MaxQuantity}.");
        }
        var cleanNotes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (cleanNotes?.Length > Item.MaxNotesLength)
        {
            throw new InvalidInputException("notes", $"The notes can have at most {Item.MaxNotesLength} characters.");
        }
        return new ItemDetails(
            cleanName,
            roomId == Guid.Empty ? null : roomId,
            Text(category, "category", Item.MaxCategoryLength),
            Text(brand, "brand", Item.MaxBrandLength),
            Text(model, "model", Item.MaxModelLength),
            Text(serialNumber, "serialNumber", Item.MaxSerialNumberLength),
            count,
            purchasedOn,
            Amount(purchasePrice, "purchasePrice"),
            Amount(currentValue, "currentValue"),
            warrantyUntil,
            cleanNotes,
            CleanTags(tags));
    }

    /// <summary>One line of text (trimmed, single spaces), or null for an empty value.</summary>
    /// <exception cref="InvalidInputException">The text is too long.</exception>
    public static string? Text(string? value, string field, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        var text = TagText.OneLine(value);
        if (text.Length > maxLength)
        {
            throw new InvalidInputException(field, $"The {field} can have at most {maxLength} characters.");
        }
        return text;
    }

    /// <summary>An amount, rounded to cents (half away from zero).</summary>
    /// <exception cref="InvalidInputException">The amount is less than 0 or too large.</exception>
    public static decimal? Amount(decimal? value, string field)
    {
        if (value is not { } amount)
        {
            return null;
        }
        if (amount < 0 || amount > MaxAmount)
        {
            throw new InvalidInputException(field, $"The amount must be from 0 to {MaxAmount:0.00}.");
        }
        return Math.Round(amount, Item.AmountScale, MidpointRounding.AwayFromZero);
    }

    public void ApplyTo(Item item)
    {
        item.Name = Name;
        item.RoomId = RoomId;
        item.Category = Category;
        item.Brand = Brand;
        item.Model = Model;
        item.SerialNumber = SerialNumber;
        item.Quantity = Quantity;
        item.PurchasedOn = PurchasedOn;
        item.PurchasePrice = PurchasePrice;
        item.CurrentValue = CurrentValue;
        item.WarrantyUntil = WarrantyUntil;
        item.Notes = Notes;
        item.Tags = TagText.Store(Tags);
    }
}
