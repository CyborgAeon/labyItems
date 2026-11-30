using labyItems.Models.Authentication;

namespace labyItems.Services;

public static class AccountDeletion
{
    /// <summary>Removes the saved credentials and every locally stored file for the account.</summary>
    public static async Task DeleteAsync(StoredAccount account, Window window)
    {
        var session = LabyrintheSession.Shared;
        // Seal and close the open workspace first so its vault is not rewritten after deletion.
        if (IsCurrent(account)) await AccountNavigation.SwitchAsync(window);

        if (account.HasEmail)
            AccountStorageCoordinator.DeleteAccountData(account.Key);
        if (session.AccountProfiles != null)
            await session.AccountProfiles.RemoveAsync(account.Key);
        new DeviceSavedLoginStorage().Remove();
    }

    public static bool IsCurrent(StoredAccount account)
    {
        var session = LabyrintheSession.Shared;
        return session.IsAuthenticated && !session.IsFallback
            && string.Equals(session.Email.Trim(), account.Key, StringComparison.OrdinalIgnoreCase);
    }
}
