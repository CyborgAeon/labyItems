using labyItems.Models.NonStandard;
using AbilityCardPage = labyItems.Pages.AbilityCard.AbilityCard;
using ClassCardPage = labyItems.Pages.ClassCard.ClassCard;
using EvocationCardPage = labyItems.Pages.EvocationCard.EvocationCard;
using MiracleCardPage = labyItems.Pages.MiracleCard.MiracleCard;
using NeuronicCardPage = labyItems.Pages.NeuronicCard.NeuronicCard;
using RaceCardPage = labyItems.Pages.RaceCard.RaceCard;
using SpellCardPage = labyItems.Pages.SpellCard.SpellCard;
using labyItems.Services;

namespace labyItems.Pages.NonStandard;

internal static class NonStandardAppPages
{
    public static CharacterAssignmentOptionVm? GetAssignedCharacter(NonStandardWalletEntry entry)
    {
        PointsAppAccess.RequireOwner(entry.OwnerAccountKey);
        var character = string.IsNullOrWhiteSpace(entry.AssignedCharacterId)
            ? null
            : LiteDbService.GetCharacterById(entry.AssignedCharacterId);
        return character == null ? null : new(character.Id, character.Name, character.PlayerName, character.Class);
    }

    public static Page CreateReview(NonStandardWalletEntry entry)
        => entry.EntityType switch
        {
            NonStandardEntityType.CharacterClass => new ClassCardPage(entry.Name, ClassService.ReadSavedApp(entry)),
            NonStandardEntityType.CharacterRace => new RaceCardPage(entry.Name, PeopleService.ReadSavedApp(entry)),
            NonStandardEntityType.Ability => new AbilityCardPage(EvolutionService.ReadSavedAbility(entry)),
            NonStandardEntityType.Spell => new SpellCardPage(SpellService.ReadSavedApp(entry)),
            NonStandardEntityType.Miracle => new MiracleCardPage(MiracleService.ReadSavedApp(entry)),
            NonStandardEntityType.Evocation => new EvocationCardPage(DruidEvocationService.ReadSavedApp(entry)),
            NonStandardEntityType.Neuronic => new NeuronicCardPage(NeuronicService.ReadSavedApp(entry)),
            _ => new NonStandardDocumentLinksPage(entry)
        };

    public static async Task OpenEditorAsync(INavigation navigation, NonStandardWalletEntry entry)
    {
        PointsAppAccess.RequireOwner(entry.OwnerAccountKey);
        switch (entry.EntityType)
        {
            case NonStandardEntityType.CharacterClass:
                var classPage = new NonStandardClassCreatePage();
                await navigation.PushAsync(classPage);
                await classPage.LoadFromWalletEntryAsync(entry);
                break;
            case NonStandardEntityType.CharacterRace:
                var racePage = new NonStandardLegacyCreatePage { FixedEntityTypeKey = entry.EntityType.ToString() };
                await navigation.PushAsync(racePage);
                await racePage.LoadFromWalletEntryAsync(entry);
                break;
            default:
                Page page = entry.EntityType switch
                {
                    NonStandardEntityType.Ability => new NonStandardAbilityCreatePage(entry),
                    NonStandardEntityType.Spell => new NonStandardSpellCreatePage(entry),
                    NonStandardEntityType.Miracle => new NonStandardMiracleCreatePage(entry),
                    NonStandardEntityType.Evocation => new NonStandardEvocationCreatePage(entry),
                    NonStandardEntityType.Neuronic => new NonStandardNeuronicCreatePage(entry),
                    _ => throw new InvalidOperationException("This app has no rules editor.")
                };
                await navigation.PushAsync(page);
                break;
        }
    }
}
