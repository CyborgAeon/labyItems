namespace labyItems.Helpers;

/// <summary>
/// Central source of truth for image-backed application icons and themed artwork.
/// Font-backed icons belong in <see cref="FontAwesomeGlyphs"/>.
/// SVG sources are converted to PNG by MAUI, so they are referenced with a .png extension.
/// </summary>
public static class IconAssets
{
    public const string Neuronic = "icon_neuronics.svg";

    /// <summary>Labyrinthe logo for the current theme.</summary>
    public static string Logo => Theming.ThemePalette.IsDark ? "logo_dark.png" : "logo_light.png";

    // Etched sepia section headers (1440x540, scene on the right, left third left clear for the title).
    public static string HomeBanner => global::labyItems.Theming.ThemePalette.Image("banner_home.jpg");
    public static string LoginBanner => global::labyItems.Theming.ThemePalette.Image("banner_login.jpg");
    public static string SearchBanner => global::labyItems.Theming.ThemePalette.Image("banner_search.jpg");
    public static string SettingsBanner => global::labyItems.Theming.ThemePalette.Image("banner_settings.jpg");
    public static string RacesBanner => global::labyItems.Theming.ThemePalette.Image("banner_races.jpg");
    public static string MultiRacesBanner => global::labyItems.Theming.ThemePalette.Image("banner_multiraces.jpg");
    public static string ClassesBanner => global::labyItems.Theming.ThemePalette.Image("banner_classes.jpg");
    public static string MultiClassesBanner => global::labyItems.Theming.ThemePalette.Image("banner_multiclasses.jpg");
    public static string AbilitiesBanner => global::labyItems.Theming.ThemePalette.Image("banner_abilities.jpg");
    public static string SpecialisationsBanner => global::labyItems.Theming.ThemePalette.Image("banner_specialisations.jpg");
    public static string SpellsBanner => global::labyItems.Theming.ThemePalette.Image("banner_spells.jpg");
    public static string MiraclesBanner => global::labyItems.Theming.ThemePalette.Image("banner_miracles.jpg");
    public static string EvocationsBanner => global::labyItems.Theming.ThemePalette.Image("banner_evocations.jpg");
    public static string NeuronicsBanner => global::labyItems.Theming.ThemePalette.Image("banner_neuronics.jpg");
    public static string GuildsBanner => global::labyItems.Theming.ThemePalette.Image("banner_guilds.jpg");
    public static string ItemsBanner => global::labyItems.Theming.ThemePalette.Image("banner_items.jpg");
    public static string ItemWalletBanner => global::labyItems.Theming.ThemePalette.Image("banner_itemwallet.jpg");
    public static string ItemTemplatesBanner => global::labyItems.Theming.ThemePalette.Image("banner_itemtemplates.jpg");
    public static string IspCalculatorBanner => global::labyItems.Theming.ThemePalette.Image("banner_ispcalculator.jpg");
    public static string MpCalculatorBanner => global::labyItems.Theming.ThemePalette.Image("banner_mpcalculator.jpg");
    public static string WeaponsBanner => global::labyItems.Theming.ThemePalette.Image("banner_weapons.jpg");
    public static string ArmourBanner => global::labyItems.Theming.ThemePalette.Image("banner_armour.jpg");
    public static string ShieldsBanner => global::labyItems.Theming.ThemePalette.Image("banner_shields.jpg");
    public static string ConsumablesBanner => global::labyItems.Theming.ThemePalette.Image("banner_consumables.jpg");
    public static string CharmsBanner => global::labyItems.Theming.ThemePalette.Image("banner_charms.jpg");
    public static string MagicItemsBanner => global::labyItems.Theming.ThemePalette.Image("banner_magicitems.jpg");
    public static string SpiritItemsBanner => global::labyItems.Theming.ThemePalette.Image("banner_spirititems.jpg");
    public static string CraftingBanner => global::labyItems.Theming.ThemePalette.Image("banner_crafting.jpg");
    public static string CreationsBanner => global::labyItems.Theming.ThemePalette.Image("banner_creations.jpg");
    public static string ScrollBuilderBanner => global::labyItems.Theming.ThemePalette.Image("banner_scrollbuilder.jpg");
    public static string CharactersBanner => global::labyItems.Theming.ThemePalette.Image("banner_characters.jpg");
    public static string CharacterBuilderBanner => global::labyItems.Theming.ThemePalette.Image("banner_characterbuilder.jpg");
    public static string AdvanceCharacterBanner => global::labyItems.Theming.ThemePalette.Image("banner_advancecharacter.jpg");
    public static string CharacterWalletBanner => global::labyItems.Theming.ThemePalette.Image("banner_characterwallet.jpg");
    public static string BattleboardBanner => global::labyItems.Theming.ThemePalette.Image("banner_battleboard.jpg");
    public static string WorldMapBanner => global::labyItems.Theming.ThemePalette.Image("banner_worldmap.jpg");
    public static string CalendarBanner => global::labyItems.Theming.ThemePalette.Image("banner_calendar.jpg");
    public static string BookingsBanner => global::labyItems.Theming.ThemePalette.Image("banner_bookings.jpg");
    public static string TradeBanner => global::labyItems.Theming.ThemePalette.Image("banner_trade.jpg");

    public static string ParchmentRowEven => global::labyItems.Theming.ThemePalette.Image("parchment_even.jpg");
    public static string ParchmentRowOdd => global::labyItems.Theming.ThemePalette.Image("parchment_odd.jpg");

    public static string ParchmentRow(bool isAlternate) => isAlternate ? ParchmentRowOdd : ParchmentRowEven;

    /// <summary>Seal for a single class bracket key such as "warrior".</summary>
    public static string BracketSeal(string bracketKey) => $"bracket_{bracketKey}.png";

    /// <summary>Split seal for a dual-bracket class, left bracket first.</summary>
    public static string BracketSplitSeal(string leftKey, string rightKey) => $"bracket_{leftKey}_{rightKey}.png";

    /// <summary>Seal for a race key such as "dwarf".</summary>
    public static string RaceSeal(string raceKey) => $"race_{raceKey}.png";

    /// <summary>Seal for an item type key such as "magic".</summary>
    public static string ItemTypeSeal(string itemTypeKey) => $"itemtype_{itemTypeKey}.png";
}
