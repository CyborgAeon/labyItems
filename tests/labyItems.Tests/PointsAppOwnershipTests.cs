using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using labyItems.Models;
using labyItems.Models.Documents;
using labyItems.Models.NonStandard;
using labyItems.Services;
using Xunit;

namespace labyItems.Tests;

public sealed class PointsAppOwnershipTests
{
    private const string Owner = "bradleyjamesbarfoot@gmail.com";

    [Theory]
    [InlineData(NonStandardEntityType.Ability)]
    [InlineData(NonStandardEntityType.Spell)]
    [InlineData(NonStandardEntityType.Miracle)]
    [InlineData(NonStandardEntityType.Evocation)]
    [InlineData(NonStandardEntityType.Neuronic)]
    [InlineData(NonStandardEntityType.CharacterClass)]
    [InlineData(NonStandardEntityType.CharacterRace)]
    public async Task DefinitionsAndLinkedDocumentsAreVisibleOnlyToTheirOwningMember(NonStandardEntityType kind)
    {
        using var fixture = new WorkspaceFixture();
        await fixture.SignIn(Owner);
        var ownerKey = PointsAppAccess.CurrentOwnerKey!;
        var request = new NonStandardSaveRequest
        {
            EntityType = kind, Name = "Private " + kind,
            OwnerAccountKey = ownerKey,
            DataJson = "{\"description\":\"Private points app\",\"ownerAccountKey\":\"forged-owner\"}",
            LifeScaleRaceName = "Human", LifeScaleClassName = "Warrior",
            LifeScalePoints = Enumerable.Range(1, 8).Select(_ => new LifeScalePoint(10, 5)).ToList()
        };
        await NonStandardContentService.SaveAsync(request);
        var entry = Assert.Single(await NonStandardContentService.GetWalletEntriesAsync());
        Assert.Equal(request.Name, entry.Name);
        using var json = JsonDocument.Parse(entry.DataJson);
        Assert.Equal(ownerKey, json.RootElement.GetProperty("ownerAccountKey").GetString());
        Assert.True(PointsAppAccess.CanSeeDefinition(entry.DataJson));
        var file = new DocumentReferenceCapture(DocumentReferenceKinds.LocalPath, "/private/points-app.pdf", "/private/points-app.pdf", null,
            "/private/points-app.pdf", "points-app.pdf", "application/pdf");
        await NonStandardContentService.SaveDocumentLinkAsync(kind, request.Name, "Approval", file, ownerKey);
        var document = Assert.Single(await NonStandardContentService.GetDocumentLinksAsync(kind, request.Name));
        Assert.True(NonStandardContentService.CanAccessDocument(document));
        Assert.False(NonStandardContentService.CanAccessDocument(document with { PersistentReference = "/private/someone-else.pdf" }));
        var staleRequest = new NonStandardSaveRequest { EntityType = kind, Name = "Stale editor", OwnerAccountKey = ownerKey };

        await fixture.SignIn("someone-else@example.com");
        Assert.Empty(await NonStandardContentService.GetWalletEntriesAsync());
        Assert.Empty(await NonStandardContentService.GetDocumentLinksAsync(kind, request.Name));
        Assert.False(PointsAppAccess.CanSeeDefinition(entry.DataJson));
        Assert.False(NonStandardContentService.CanAccessDocument(document));
        Assert.Throws<InvalidOperationException>(() => NonStandardContentService.RequireDocumentAccess(document));
        await Assert.ThrowsAsync<InvalidOperationException>(() => NonStandardContentService.SaveAsync(staleRequest));
        await Assert.ThrowsAsync<InvalidOperationException>(() => NonStandardContentService.SaveDocumentLinkAsync(kind, request.Name, "Stale upload", file, ownerKey));

        await fixture.Guest();
        Assert.Empty(await NonStandardContentService.GetWalletEntriesAsync());
        Assert.Empty(await NonStandardContentService.GetDocumentLinksAsync(kind, request.Name));
        Assert.False(PointsAppAccess.CanSeeDefinition(entry.DataJson));
        Assert.False(NonStandardContentService.CanAccessDocument(document));
        await Assert.ThrowsAsync<InvalidOperationException>(() => NonStandardContentService.SaveAsync(staleRequest));

        await fixture.Admin();
        Assert.False(PointsAppAccess.CanSeeDefinition(entry.DataJson));
        Assert.Empty(await NonStandardContentService.GetWalletEntriesAsync());
        Assert.False(NonStandardContentService.CanAccessDocument(document));

        await fixture.SignIn(Owner);
        Assert.True(PointsAppAccess.CanSeeDefinition(entry.DataJson));
        Assert.Equal(request.Name, Assert.Single(await NonStandardContentService.GetWalletEntriesAsync()).Name);
        Assert.True(NonStandardContentService.CanAccessDocument(document));
        await NonStandardContentService.DeleteDocumentLinkAsync(document.Id);
        Assert.False(NonStandardContentService.CanAccessDocument(document));
    }

    [Fact]
    public async Task NamedReferencesKeepTheirOwnAttachmentsAndAssignmentsAcrossAccountSwitches()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.SignIn(Owner);
        var ownerKey = PointsAppAccess.CurrentOwnerKey!;
        var character = new Character { Name = "Alyssa" };
        LiteDbService.UpsertCharacter(character);

        var webLink = NonStandardContentService.CreateWebLink("https://example.test/approval");
        var photo = new DocumentReferenceCapture(
            DocumentReferenceKinds.LocalPath, "/private/approval.jpg", null, null,
            "approval.jpg", "approval.jpg", "image/jpeg");
        await Assert.ThrowsAsync<InvalidOperationException>(() => NonStandardContentService.SaveAppReferenceAsync(
            "Incomplete", false, photo with { PersistentReference = "" }, ownerKey));
        await NonStandardContentService.SaveAppReferenceAsync("Approval", true, webLink, ownerKey);
        await NonStandardContentService.SaveAppReferenceAsync("Approval", false, photo, ownerKey);

        var entries = await NonStandardContentService.GetWalletEntriesAsync();
        Assert.Equal(2, entries.Count);
        var campaign = Assert.Single(entries, entry => entry.Subtitle == "Campaign continuity app");
        var points = Assert.Single(entries, entry => entry.Subtitle == "Points app");
        Assert.NotEqual(campaign.DocumentKey, points.DocumentKey);
        var link = Assert.Single(await NonStandardContentService.GetDocumentLinksAsync(campaign.EntityType, campaign.DocumentKey));
        Assert.Equal(webLink.PersistentReference, link.PersistentReference);
        Assert.True(NonStandardContentService.CanAccessDocument(link));
        var image = Assert.Single(await NonStandardContentService.GetDocumentLinksAsync(points.EntityType, points.DocumentKey));
        Assert.Equal(photo.PersistentReference, image.PersistentReference);

        await NonStandardContentService.AssignAppAsync(campaign, character.Id);
        await fixture.SignIn("someone-else@example.com");
        Assert.Empty(await NonStandardContentService.GetWalletEntriesAsync());
        Assert.False(NonStandardContentService.CanAccessDocument(link));
        await Assert.ThrowsAsync<InvalidOperationException>(() => NonStandardContentService.AssignAppAsync(campaign, character.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() => NonStandardContentService.SaveAppReferenceAsync(
            "Stale", true, webLink, ownerKey));

        await fixture.SignIn(Owner);
        var reopened = await NonStandardContentService.GetWalletEntriesAsync();
        Assert.Equal(character.Id, Assert.Single(reopened, entry => entry.Id == campaign.Id).AssignedCharacterId);
        Assert.True(string.IsNullOrEmpty(Assert.Single(reopened, entry => entry.Id == points.Id).AssignedCharacterId));
        Assert.True(NonStandardContentService.CanAccessDocument(link));
    }

    [Fact]
    public async Task AssigningExistingDefinitionPreservesItsFieldsAndSurvivesEdits()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.SignIn(Owner);
        var character = new Character { Name = "Alyssa" };
        LiteDbService.UpsertCharacter(character);
        var request = new NonStandardSaveRequest
        {
            OwnerAccountKey = PointsAppAccess.CurrentOwnerKey!,
            EntityType = NonStandardEntityType.Spell,
            Name = "Private spell",
            DataJson = """{"level":5,"isAdvanced":null,"description":"A saved spell."}"""
        };
        await NonStandardContentService.SaveAsync(request);
        var original = Assert.Single(await NonStandardContentService.GetWalletEntriesAsync());
        await NonStandardContentService.AssignAppAsync(original, character.Id);

        var assigned = Assert.Single(await NonStandardContentService.GetWalletEntriesAsync());
        Assert.Equal(character.Id, assigned.AssignedCharacterId);
        using var json = JsonDocument.Parse(assigned.DataJson);
        Assert.Equal("A saved spell.", json.RootElement.GetProperty("description").GetString());
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("isAdvanced").ValueKind);
        Assert.Equal(5, json.RootElement.GetProperty("level").GetInt32());

        request.DataJson = """{"description":"Edited spell."}""";
        await NonStandardContentService.SaveAsync(request);
        Assert.Equal(character.Id, Assert.Single(await NonStandardContentService.GetWalletEntriesAsync()).AssignedCharacterId);
    }

    [Fact]
    public async Task EditingTheSavedMiracleKeepsItsIdentityPhotoAndAssignmentUntilDeletion()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.SignIn(Owner);
        var owner = PointsAppAccess.CurrentOwnerKey!;
        var character = new Character { Name = "Assigned character" };
        LiteDbService.UpsertCharacter(character);
        await NonStandardContentService.SaveAsync(new NonStandardSaveRequest
        {
            OwnerAccountKey = owner,
            EntityType = NonStandardEntityType.Miracle,
            Name = "First name",
            DataJson = """{"isAdvanced":"true","power":5,"description":"Saved description","customField":"Keep this"}""",
            AssignedCharacterId = character.Id,
            AssignedCharacterName = character.Name
        });
        var first = Assert.Single(await NonStandardContentService.GetWalletEntriesAsync());
        var photo = new DocumentReferenceCapture(DocumentReferenceKinds.EmbeddedAppPhoto,
            "aW1hZ2U=", null, null, "approval.jpg", "approval.jpg", "image/jpeg");
        await NonStandardContentService.SaveDocumentLinkAsync(first.EntityType, first.DocumentKey, "Approval", photo, owner);
        var storedPhoto = Assert.Single(await NonStandardContentService.GetDocumentLinksAsync(first.EntityType, first.DocumentKey));

        var draft = MiracleService.ReadSavedApp(first);
        Assert.True(draft.isAdvanced);
        Assert.Equal(5, draft.power);
        Assert.Equal("Saved description", draft.description);
        draft.description = "Edited description";
        await NonStandardContentService.SaveAsync(new NonStandardSaveRequest
        {
            OwnerAccountKey = owner,
            ExistingEntry = first,
            EntityType = first.EntityType,
            Name = "Updated name",
            DataJson = JsonSerializer.Serialize(draft)
        });

        var edited = Assert.Single(await NonStandardContentService.GetWalletEntriesAsync());
        Assert.Equal(first.Id, edited.Id);
        Assert.Equal("Updated name", edited.Name);
        Assert.True(edited.HasPhoto);
        Assert.Equal(character.Id, edited.AssignedCharacterId);
        Assert.Contains("Keep this", edited.DataJson);
        Assert.Equal("Edited description", MiracleService.ReadSavedApp(edited).description);
        Assert.Empty(await NonStandardContentService.GetDocumentLinksAsync(first.EntityType, first.DocumentKey));
        var moved = Assert.Single(await NonStandardContentService.GetDocumentLinksAsync(edited.EntityType, edited.DocumentKey));
        Assert.Equal(storedPhoto.Id, moved.Id);
        Assert.Equal(photo.PersistentReference, moved.PersistentReference);

        await fixture.SignIn("someone-else@example.com");
        await Assert.ThrowsAsync<InvalidOperationException>(() => NonStandardContentService.DeleteAppAsync(edited));
        await fixture.SignIn(Owner);
        await NonStandardContentService.DeleteAppAsync(edited);
        Assert.Empty(await NonStandardContentService.GetWalletEntriesAsync());
        Assert.Empty(await NonStandardContentService.GetDocumentLinksAsync(edited.EntityType, edited.DocumentKey));
        Assert.False(NonStandardContentService.CanAccessDocument(moved));
        Assert.NotNull(LiteDbService.GetCharacterById(character.Id));
    }

    [Theory]
    [InlineData(NonStandardEntityType.Ability)]
    [InlineData(NonStandardEntityType.Evocation)]
    [InlineData(NonStandardEntityType.CharacterClass)]
    [InlineData(NonStandardEntityType.CharacterRace)]
    public async Task DeleteRemovesSavedDefinitionAndItsLifeScales(NonStandardEntityType type)
    {
        using var fixture = new WorkspaceFixture();
        await fixture.SignIn(Owner);
        await NonStandardContentService.SaveAsync(new NonStandardSaveRequest
        {
            OwnerAccountKey = PointsAppAccess.CurrentOwnerKey!,
            EntityType = type,
            Name = "Deletable app",
            DataJson = """{"description":"Saved description"}""",
            LifeScaleRaceName = "Human",
            LifeScaleClassName = "Warrior",
            LifeScalePoints = Enumerable.Repeat(new LifeScalePoint(10, 5), 8).ToArray()
        });
        var entry = Assert.Single(await NonStandardContentService.GetWalletEntriesAsync());
        if (type is NonStandardEntityType.CharacterClass or NonStandardEntityType.CharacterRace)
            Assert.Single(NonStandardContentService.GetLifeScales(type, entry.Name));
        if (type == NonStandardEntityType.Ability)
            Assert.Equal("Saved description", EvolutionService.ReadSavedAbility(entry).Description);

        await NonStandardContentService.DeleteAppAsync(entry);
        Assert.Empty(await NonStandardContentService.GetWalletEntriesAsync());
        Assert.Empty(NonStandardContentService.GetLifeScales(type, entry.Name));
    }

    [Theory]
    [InlineData("{\"nonStandard\":true}")]
    [InlineData("{\"NonStandard\":\"true\"}")]
    [InlineData("{\"isNonStandard\":1}")]
    [InlineData("{\"ownerAccountKey\":\"someone-else\"}")]
    public void PrivateDefinitionsAreHiddenWithoutAnAuthenticatedMember(string json)
    {
        var previous = AccountDataAccess.Workspace;
        try
        {
            AccountDataAccess.Workspace = null;
            Assert.False(PointsAppAccess.CanSeeDefinition(json));
            Assert.True(PointsAppAccess.CanSeeDefinition("{\"name\":\"Public standard ability\"}"));
            Assert.Null(PointsAppAccess.CurrentOwnerKey);
        }
        finally { AccountDataAccess.Workspace = previous; }
    }

    private sealed class WorkspaceFixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        private readonly AccountWorkspace? _previous = AccountDataAccess.Workspace;
        private readonly Func<string>? _previousDatabaseProvider = LiteDbService.PersonalDatabasePathProvider;
        private readonly LabyrintheSession _session = new(new HttpClient(new LoginHandler()));
        private readonly AccountWorkspace _workspace;
        private readonly Dictionary<string, byte[]> _keys = new();
        public WorkspaceFixture()
        {
            Directory.CreateDirectory(_root);
            var seed = Path.Combine(_root, "public.db");
            LightweightMigrator.ApplyInitialSchema(seed);
            _workspace = new AccountWorkspace(_session, Path.Combine(_root, "vaults"), Path.Combine(_root, "working"), seed, Key);
            AccountDataAccess.Workspace = _workspace;
            LiteDbService.PersonalDatabasePathProvider = _workspace.RequireDatabase;
        }
        private Task<byte[]> Key(string account)
        {
            if (!_keys.TryGetValue(account, out var key)) _keys[account] = key = RandomNumberGenerator.GetBytes(32);
            return Task.FromResult(key.ToArray());
        }
        private void Close() { _workspace.Close(); _session.Logout(); }
        public async Task SignIn(string email) { Close(); Assert.True(await _session.LoginAsync(email, "member-password")); await _workspace.OpenAsync(); }
        public async Task Guest() { Close(); _session.LoginAsGuest(); await _workspace.OpenAsync(); }
        public async Task Admin() { Close(); Assert.True(await _session.LoginAsync("admin", "admin")); await _workspace.OpenAsync(); }
        public void Dispose()
        {
            _workspace.Close();
            _session.Logout();
            AccountDataAccess.Workspace = _previous;
            LiteDbService.PersonalDatabasePathProvider = _previousDatabaseProvider;
            Directory.Delete(_root, true);
        }
    }
    private sealed class LoginHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(new HttpResponseMessage(request.Method == HttpMethod.Post ? HttpStatusCode.Found : HttpStatusCode.OK)
            { Content = new StringContent("<input name='field[first_name]' value='Bradley'><input name='field[last_name]' value='Barfoot'>") });
    }
}
