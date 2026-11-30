using System.Collections.ObjectModel;
using labyItems.Infrastructure;
using labyItems.Models.Search;
using labyItems.Services;

namespace labyItems.Pages.Settings;

public sealed class SettingsVm : ObservableObject
{
    private bool _isDarkTheme = ThemeService.Current == AppTheme.Dark;
    private bool _hasNoAccounts = true;

    public ObservableCollection<SearchFilterSettingsVm> SearchScopes { get; } =
    [
        new("Global", GlobalSearchKind.Global, allowAllKinds: true),
        new("Spells", GlobalSearchKind.Spell, allowAllKinds: false),
        new("Miracles", GlobalSearchKind.Miracle, allowAllKinds: false),
        new("Evocations", GlobalSearchKind.Evocation, allowAllKinds: false),
        new("Neuronics", GlobalSearchKind.Neuronic, allowAllKinds: false),
        new("Abilities", GlobalSearchKind.Ability, allowAllKinds: false)
    ];

    public ObservableCollection<StoredAccountRowVm> Accounts { get; } = new();

    public bool IsDarkTheme
    {
        get => _isDarkTheme;
        set
        {
            if (SetProperty(ref _isDarkTheme, value))
                ThemeService.Set(value ? AppTheme.Dark : AppTheme.Light);
        }
    }

    public bool HasNoAccounts
    {
        get => _hasNoAccounts;
        private set => SetProperty(ref _hasNoAccounts, value);
    }

    public bool CanTransfer => AccountProfileTransfer.CanTransfer;

    public async Task LoadAccountsAsync()
    {
        var stored = LabyrintheSession.Shared.AccountProfiles is { } profiles
            ? await profiles.ListAsync()
            : [];
        Accounts.Clear();
        foreach (var account in stored)
            Accounts.Add(new StoredAccountRowVm(account, AccountDeletion.IsCurrent(account)));
        HasNoAccounts = Accounts.Count == 0;
    }
}
