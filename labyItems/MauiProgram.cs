using Microsoft.Extensions.Logging;
using System.IO;
using System.Reflection;
#if !IOS
using FluentMigrator.Runner;
#endif
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Storage;
using Microsoft.Maui.LifecycleEvents;
using Microsoft.Maui.Handlers;
using MigrationsLib.Migrations;
using labyItems.Services;
using labyItems.Helpers;
#if MAUI_DEVFLOW
using Microsoft.Maui.DevFlow.Agent;
#endif
#if ANDROID
using Android.Views;
#endif
#if IOS || MACCATALYST
using UIKit;
#endif

namespace labyItems;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		var builder = MauiApp.CreateBuilder();
#if MAUI_DEVFLOW
		builder.AddMauiDevFlowAgent();
#endif
#if ANDROID
        builder.ConfigureMauiHandlers(handlers => handlers.AddHandler<labyItems.Controls.LoginEntry, labyItems.Platforms.Android.LoginEntryHandler>());
#endif
        CalendarEventStore.Shared.Cache = new FileCalendarEventCache(Path.Combine(FileSystem.AppDataDirectory, "calendar-cache"));
        LabyrintheSession.Shared.AccountProfiles = new AccountProfileCache(
            () => SecureStorage.Default.GetAsync("labyrinthe.account-profile.v1"),
            json => SecureStorage.Default.SetAsync("labyrinthe.account-profile.v1", json));

		EntryHandler.Mapper.AppendToMapping("GlobalKeyboardAvoidance", (handler, view) =>
		{
			if (view is Microsoft.Maui.Controls.VisualElement visual)
				GlobalKeyboardAvoidance.Attach(visual);
		});
		EditorHandler.Mapper.AppendToMapping("GlobalKeyboardAvoidance", (handler, view) =>
		{
			if (view is Microsoft.Maui.Controls.VisualElement visual)
				GlobalKeyboardAvoidance.Attach(visual);
		});
		SearchBarHandler.Mapper.AppendToMapping("GlobalKeyboardAvoidance", (handler, view) =>
		{
			if (view is Microsoft.Maui.Controls.VisualElement visual)
				GlobalKeyboardAvoidance.Attach(visual);
		});
		TabbedViewHandler.Mapper.AppendToMapping("DisableIosTabCustomization", (handler, view) =>
		{
#if IOS || MACCATALYST
			if (handler.PlatformView is not UITabBarController controller)
				return;

			controller.CustomizableViewControllers = Array.Empty<UIViewController>();
			if (controller.Editing)
				controller.SetEditing(false, false);

			if (controller.MoreNavigationController.Editing)
				controller.MoreNavigationController.SetEditing(false, false);
#endif
		});

		// Path for the app's DB used by migrations and runtime. For local testing this will be in AppData.
		var dbPath = Path.Combine(FileSystem.AppDataDirectory, "laby.db");
		Directory.CreateDirectory(Path.GetDirectoryName(dbPath) ?? FileSystem.AppDataDirectory);

		// Initialize SQLite raw provider on platforms (ensures native libs are available)
		try
		{
			SQLitePCL.Batteries_V2.Init();
		}
		catch
		{
			// If Batteries init fails, migrations that require ADO.NET may still fail later; we catch to avoid startup crash here.
		}

			builder
				.UseMauiApp<App>()
				.ConfigureFonts(fonts =>
				{
					fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
					fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
					fonts.AddFont("LibreCaslonText-Regular.ttf", "LibreCaslonTextRegular");
					fonts.AddFont("LibreCaslonText-Bold.ttf", "LibreCaslonTextBold");
					fonts.AddFont("LibreCaslonText-Italic.ttf", "LibreCaslonTextItalic");
					fonts.AddFont("fa-solid-900.ttf", "FASolid");
					fonts.AddFont("Mana_Glyphs_smart_v2.ttf", "ManaGlyphs");
					fonts.AddFont("Mana_Glyphs_handwritten_style.ttf", "ManaGlyphsBasic");
					fonts.AddFont("Spirit_Runes.ttf", "SpiritRunes");
					fonts.AddFont("Ogham.ttf", "OghamFont");
					fonts.AddFont("WolfsBane-Regular.ttf", "WolfsBane");
				})
				.ConfigureLifecycleEvents(events =>
				{
#if ANDROID
					events.AddAndroid(android =>
					{
						android.OnCreate((activity, _) =>
						{
							activity?.Window?.SetSoftInputMode(SoftInput.AdjustResize | SoftInput.StateHidden);
						});
					});
#endif
				});

#if !IOS && !ANDROID
		// Register FluentMigrator runner to apply migrations against the app DB.
		builder.Services.AddFluentMigratorCore()
			.ConfigureRunner(rb => rb
				.AddSQLite()
				.WithGlobalConnectionString($"Data Source={dbPath}")
				.ScanIn(typeof(MigrationsLib.Migrations.InitialMigration).Assembly).For.Migrations())
			.AddLogging(lb =>
			{
				lb.ClearProviders();
				lb.AddDebug();
			});
#endif

		// Register default-db installer which will copy a packaged laby.db on first-run (if present)
		builder.Services.AddSingleton<Services.IDefaultDatabaseInstaller, Services.DefaultDatabaseInstaller>();
		builder.Services.AddSingleton<Services.IEvolutionDataSynchronizer, Services.EvolutionDataSynchronizer>();
		builder.Services.AddSingleton<Services.IAbilityDefinitionDataSynchronizer, Services.AbilityDefinitionDataSynchronizer>();
		builder.Services.AddSingleton<Services.ICharacterReferenceDataSynchronizer, Services.CharacterReferenceDataSynchronizer>();
        builder.Services.AddSingleton<Services.IReferenceCatalogueDataSynchronizer, Services.ReferenceCatalogueDataSynchronizer>();
		builder.Services.AddSingleton<Services.IPackagedDatabaseSynchronizer, Services.PackagedDatabaseSynchronizer>();
		builder.Services.AddSingleton<Services.ICacheMaintenanceService, Services.CacheMaintenanceService>();
		builder.Services.AddSingleton<Services.IDatabaseInitializer, Services.DatabaseInitializer>();
		builder.Services.AddSingleton<Services.IStartupInitializationService, Services.StartupInitializationService>();
		builder.Services.AddSingleton<IBattleboardExportService, BattleboardExportService>();
		builder.Services.AddSingleton<IBattleboardDocumentService, BattleboardDocumentService>();
		builder.Services.AddSingleton<IFileService, MauiFileService>();
		builder.Services.AddSingleton<IClipboardService, MauiClipboardService>();
		builder.Services.AddSingleton<IDocumentReferenceService, DocumentReferenceService>();
		builder.Services.AddSingleton<ILauncherService, MauiLauncherService>();
		builder.Services.AddSingleton<IShareService, MauiShareService>();
		builder.Services.AddSingleton<IExportService, ExportService>();
		builder.Services.AddSingleton<IScrollDocumentService, ScrollDocumentService>();
		builder.Services.AddSingleton<ICharacterAdvancementDomainService, CharacterAdvancementDomainService>();
		builder.Services.AddSingleton<IAdvancementTabVisibilityService, AdvancementTabVisibilityService>();
		builder.Services.AddSingleton<IAdvancementValidationService, AdvancementValidationService>();
		builder.Services.AddSingleton<ICharacterCreationDataService, CharacterCreationDataService>();
		builder.Services.AddSingleton<IAdvanceCharacterDataProvider, AdvanceCharacterDataProvider>();
		builder.Services.AddSingleton<IAdvanceAbilityLookupService, AdvanceAbilityLookupService>();
		builder.Services.AddSingleton<IAbilityChoiceSetResolverService, AbilityChoiceSetResolverService>();
		builder.Services.AddSingleton<IAbilityAvailabilityService, AbilityAvailabilityService>();
		builder.Services.AddSingleton(_ => CalendarEventStore.Shared);

#if DEBUG
		builder.Logging.AddDebug();
#endif

		return builder.Build();
	}
}
