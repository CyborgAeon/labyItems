using labyItems.Models.Authentication;

namespace labyItems.Pages.Settings;

public sealed class StoredAccountRowVm(StoredAccount account, bool isCurrent)
{
    public StoredAccount Account { get; } = account;
    public bool IsCurrent { get; } = isCurrent;
    public string Name => string.IsNullOrWhiteSpace(Account.DisplayName) ? "Saved account" : Account.DisplayName;
    public string PrimaryText => Account.HasEmail ? $"{Name}\n{Account.Key}" : Name;
    public string SecondaryText => IsCurrent ? "Signed in" : string.Empty;
}
