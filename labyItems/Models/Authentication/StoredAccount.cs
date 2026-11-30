namespace labyItems.Models.Authentication;

/// <summary>An account whose verified profile is stored on this device. <paramref name="Key"/> is the stored profile key, normally the lowercase email.</summary>
public sealed record StoredAccount(string Key, string DisplayName)
{
    public bool HasEmail => Key.Contains('@');
}
