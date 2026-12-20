using Godot;
using MegaCrit.Sts2.Core.Modding;
using Volibear.Content;

namespace Volibear;

[ModInitializer(nameof(Initialize))]
public static class ModEntry
{
    private static bool compatibilityDiagnosticsInstalled;

    private static void InstallCompatibilityDiagnostics()
    {
        if (compatibilityDiagnosticsInstalled) return;
        // Localization initializes after all mod entrypoints. Observe only committed
        // patch metadata; do not re-run third-party transpilers to inspect their IL.
        try
        {
            new HarmonyLib.Harmony("Volibear.CompatibilityDiagnostics").Patch(
                HarmonyLib.AccessTools.Method(typeof(MegaCrit.Sts2.Core.Localization.LocManager), "Initialize"),
                postfix: new HarmonyLib.HarmonyMethod(typeof(ModEntry), nameof(ReportCompatibilitySnapshot))
                    { priority = HarmonyLib.Priority.Last });
            compatibilityDiagnosticsInstalled = true;
        }
        catch (System.Exception error)
        {
            GD.PushWarning("[Volibear] COMPAT_SCAN_ERROR installation: " + error);
        }
    }

    private static void ReportCompatibilitySnapshot()
    {
        try
        {
            Core.PatchCompatibilitySnapshot.Capture(typeof(ModEntry).Assembly,
                [Core.DomainSteamEruptionEffects.DamageBindingCapability]).WriteTo(line => GD.Print(line));
        }
        catch (System.Exception error)
        {
            throw new System.InvalidOperationException("[Volibear] COMPAT_SCAN_ERROR installation failed.", error);
        }
    }

    public static void Initialize()
    {
        Core.PatchPlan.Begin();
        // Pinned builds are accepted directly; any other build must show the native surface this
        // mod patches is still present, then loads with an "unverified" note instead of refusing.
        Core.SupportedGameBuild.StructuralCheck = Core.NativeCompatibility.Verify;
        Core.SupportedGameBuild.EnsureInstalled(OS.GetExecutablePath());
        GD.Print("[Volibear] BUILD_GATE " + Core.SupportedGameBuild.LastCheckSummary);
        // Diagnostic mode installs every module independently so one boot reports every
        // broken patch anchor instead of stopping at the first exception.
        var diagnostics = System.Environment.GetEnvironmentVariable("VOLIBEAR_COMPAT_DIAG") == "1";
        var failures = new System.Collections.Generic.List<string>();
        static string Describe(System.Exception error)
        {
            var text = new System.Text.StringBuilder();
            for (System.Exception? item = error; item is not null; item = item.InnerException)
                text.Append(text.Length == 0 ? string.Empty : " <- ").Append(item.GetType().Name).Append(": ").Append(item.Message);
            return text.ToString();
        }
        var modules = new System.Collections.Generic.List<Core.PatchModulePlan.Module>
        {
            new("Presentation.VolibearPresentation", [], true, Presentation.VolibearPresentation.RegisterSceneConversions),
            new("Presentation.VolibearMerchantIntegration", ["Presentation.VolibearPresentation"], true, () => Presentation.VolibearMerchantIntegration.Install()),
            new("Content.ContentRegistry", ["Presentation.VolibearMerchantIntegration"], true, ContentRegistry.Register),
            new("Core.EngageCmd", ["Content.ContentRegistry"], true, () => Core.EngageCmd.Install()),
            new("Core.CardResolutionHooks", ["Core.EngageCmd"], true, () => Core.CardResolutionHooks.Install()),
            new("Core.DomainEnemyEffects", ["Core.CardResolutionHooks"], true, () => Core.DomainEnemyEffects.Install()),
            new("Core.DomainHopperEffects", ["Core.DomainEnemyEffects"], true, () => Core.DomainHopperEffects.Install()),
            new("Core.BeastForms", ["Core.CardResolutionHooks"], true, () => Core.BeastForms.Install()),
            new("Core.AttackHistory", ["Core.CardResolutionHooks"], true, () => Core.AttackHistory.Install()),
            new("Core.TargetCosts", ["Core.CardResolutionHooks"], true, () => Core.TargetCosts.Install()),
            new("Core.PersistentBlockHooks", ["Core.TargetCosts"], true, () => Core.PersistentBlockHooks.Install()),
            new("Core.DomainSummonEffects", ["Core.DomainEnemyEffects"], true, () => Core.DomainSummonEffects.Install()),
            new("Core.DomainRevivalEffects", ["Core.DomainSummonEffects"], true, () => Core.DomainRevivalEffects.Install()),
            new("Core.DomainPassiveEffects", ["Core.DomainEnemyEffects"], true, () => Core.DomainPassiveEffects.Install()),
            new("Core.DomainCardContributions", ["Core.DomainPassiveEffects"], true, () => Core.DomainCardContributions.Install()),
            new("Core.DomainDampenTransactions", ["Core.DomainCardContributions"], true, () => Core.DomainDampenTransactions.Install()),
            new("Core.DomainSteamEruptionEffects", ["Core.DomainDampenTransactions"], true, () => Core.DomainSteamEruptionEffects.Install()),
            new("Core.DomainPlayerStatContributions", ["Core.DomainCardContributions"], true, () => Core.DomainPlayerStatContributions.Install()),
            new("Core.DomainPlayerDebuffContributions", ["Core.DomainPlayerStatContributions"], true, () =>
            {
                Core.DomainPlayerDebuffContributions.StatCancellation = Core.DomainPlayerStatContributions.ShouldCancel;
                Core.DomainPlayerDebuffContributions.Install();
            }),
            new("Core.DomainEnemyStatusContributions", ["Core.DomainEnemyEffects"], true, () => Core.DomainEnemyStatusContributions.Install()),
            new("Core.DomainEnemySpecialContributions", ["Core.DomainEnemyStatusContributions"], true, () => Core.DomainEnemySpecialContributions.Install()),
            new("Core.DomainAdditionalRevivalEffects", ["Core.DomainRevivalEffects"], true, () => Core.DomainAdditionalRevivalEffects.Install()),
            new("Presentation.VolibearPresentationBridge", ["Core.DomainPlayerDebuffContributions"], true, () => Presentation.VolibearPresentationBridge.Install()),
            new("Presentation.PowerPresentationDisabled", ["Presentation.VolibearPresentationBridge"], true, () => Presentation.PowerPresentationDisabled.Install()),
            new("Presentation.PowerStackVisual", ["Presentation.PowerPresentationDisabled"], true, () => Presentation.PowerStackVisual.Install()),
            new("Presentation.VolibearArchitectEnding", ["Content.ContentRegistry"], true, () => Presentation.VolibearArchitectEnding.Install()),
            new("Presentation.VolibearInspectPortraits", ["Content.ContentRegistry"], true, () => Presentation.VolibearInspectPortraits.Install()),
            new("Core.CompatibilityDiagnostics", ["Presentation.VolibearInspectPortraits"], true, InstallCompatibilityDiagnostics),
        };
#if STS2_BETA
        modules.Insert(3, new("Content.VolibearEpochs", ["Content.ContentRegistry"], true, VolibearEpochs.Install));
        modules.Insert(4, new("Content.VolibearRunStory", ["Content.VolibearEpochs"], true, VolibearRunStory.Install));
#endif
        var moduleFailures = Core.PatchModulePlan.Execute(modules, diagnostics,
            (name, error) =>
            {
                var message = "[Volibear] COMPAT_FAIL " + name + " :: " + Describe(error);
                GD.PushError(message);
                if (diagnostics) GD.Print(message);
            },
            name => GD.Print("[Volibear] PATCH_MODULE_OK " + name));
        failures.AddRange(moduleFailures);
        if (System.Environment.GetEnvironmentVariable("VOLIBEAR_SKIP_AUDIO_BANK") == "1")
        {
            GD.Print("[Volibear] AUDIO skipped=true");
        }
        else
        {
            try
            {
                Presentation.VolibearAudioBridge.EnsureBank();
                var eventPath = "event:/volibear/open/claw_slash";
                var guid = Presentation.VolibearAudioBridge.GuidFor(eventPath);
                GD.Print("[Volibear] AUDIO registered=" + Presentation.VolibearAudioBridge.BankPath
                    + " mapped=" + (guid is not null));
            }
            catch (System.Exception error)
            {
                GD.PushWarning("[Volibear] AUDIO bank load failed: " + error.GetType().Name + ": " + error.Message);
            }
        }
        GD.Print("[Volibear] COMPAT_SUMMARY failures=" + failures.Count);
        if (failures.Count != 0)
        {
            Core.PatchPlan.Fail();
            throw new System.InvalidOperationException("[Volibear] Initialization incomplete; failed modules: " +
                string.Join(", ", failures));
        }
#if !STS2_BETA || VOLIBEAR_DEV_PROBES
        var expectedDirectory = System.Environment.GetEnvironmentVariable("VOLIBEAR_TEST_DATA_ROOT");
        if (!string.IsNullOrEmpty(expectedDirectory))
        {
            var actual = System.IO.Path.GetFullPath(OS.GetUserDataDir());
            var expected = System.IO.Path.GetFullPath(expectedDirectory);
            if (actual != expected || MegaCrit.Sts2.Core.Platform.Steam.SteamInitializer.Initialized)
                throw new System.InvalidOperationException("Volibear test isolation assertion failed");
            GD.Print("[Volibear] ISOLATION_OK steam=false");
            var scenario = System.Environment.GetEnvironmentVariable("VOLIBEAR_TEST_SCENARIO");
            if (scenario == "baseline")
                DevelopmentBootstrap.Install();
            else if (scenario == "save-load-contract")
                SaveLoadContractProbe.Install();
            else if (scenario == "save-load-catalog")
                SaveLoadCatalogProbe.Install();
            else if (scenario == "api")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                ApiProbe.Install();
            }
            else if (scenario == "content")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                ContentProbe.Install();
            }
            else if (scenario == "engage-contract")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                EngageContractProbe.Install();
            }
            else if (scenario == "architect-ending")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                ArchitectEndingAcceptanceProbe.Install();
            }
            else if (scenario == "domain-visual")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                DomainVisualDevelopmentProbe.Install();
            }
            else if (scenario == "domain-suppression")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                DomainSuppressionAcceptanceProbe.Install();
            }
            else if (scenario == "domain-hopper")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                DomainHopperProbe.Install();
            }
            else if (scenario == "domain-contract")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                DomainContractProbe.Install();
            }
            else if (scenario == "beast-contract")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                BeastContractProbe.Install();
            }
            else if (scenario == "domain-enemy-contract")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                DomainEnemyContractProbe.Install();
            }
            else if (scenario == "persistent-contract")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                PersistentContractProbe.Install();
            }
            else if (scenario == "catalog")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                CardCatalogProbe.Install();
            }
            else if (scenario == "enemy-catalog")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                EnemyCatalogProbe.Install();
            }
            else if (scenario == "domain-summon-contract")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                var summonCase = Environment.GetEnvironmentVariable("VOLIBEAR_TEST_DOMAIN_SUMMON_CASE") ?? "";
                if (DomainSummonD17Probe.Variants.Contains(summonCase)) DomainSummonD17Probe.Install();
                else DomainSummonContractProbe.Install();
            }
            else if (scenario == "manual-play")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                ManualPlayProbe.Install();
            }
            else if (scenario == "relic-contract")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                RelicContractProbe.Install();
            }
            else if (scenario == "domain-passive-contract")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                var passiveCase = Environment.GetEnvironmentVariable("VOLIBEAR_TEST_DOMAIN_PASSIVE_CASE");
                if (passiveCase is "newapply-off" or "newapply-on" or "newapply-open" or "newapply-close" or "newapply-post")
                    NewStrengthPassiveProbe.Install();
                else if (passiveCase is "suck-off" or "suck-on")
                    SuckPassiveContractProbe.Install();
                else if (passiveCase is "plating-initial-off" or "plating-initial-on")
                    InitialPlatingContractProbe.Install();
                else if (passiveCase is "curlup-off" or "curlup-on" or "skittish-off" or "skittish-on")
                    CardPassiveContractProbe.Install();
                else PassiveContractProbe.Install();
            }
            else if (scenario == "native-suite")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                NativeVerificationSuite.Install();
            }
            else if (scenario == "catalog-face-suite")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                CatalogFaceSuite.Install();
            }
            else if (scenario == "multiplayer-suite")
            {
                // Two native network sessions create their own lobby/run. The single-player
                // bootstrap must not create a competing run or advance either peer.
                MultiplayerAcceptanceProbe.Install();
            }
            else if (scenario == "card-face-acceptance")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                CardFaceAcceptanceProbe.Install();
            }
            else if (scenario == "card-lifecycle")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                CardLifecycleAcceptanceProbe.Install();
            }
            else if (scenario == "native-run")
            {
                // Exercise normal selection / save / Continue, with no development run fixture.
                NativeRunAcceptanceProbe.Install();
            }
            else if (scenario == "presentation-acceptance")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                PresentationAcceptanceProbe.Install();
            }
            else if (scenario == "prepared-contract")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                PreparedContractProbe.Install();
            }
            else if (scenario == "prepared-choice")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                PreparedChoiceProbe.Install();
            }
            else if (scenario == "audio-receipts")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                AudioReceiptProbe.Install();
            }
            else if (scenario == "primal-contract")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                PrimalContractProbe.Install();
            }
            else if (scenario == "coupon-contract")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                CouponContractProbe.Install();
            }
            else if (scenario == "standing-extra-turn")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                StandingExtraTurnProbe.Install();
            }
            else if (scenario == "domain-dampen-transactions")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                DomainDampenTransactionsProbe.Install();
            }
            else if (scenario == "domain-card-contributions")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                DomainCardContributionsProbe.Install();
            }
            else if (scenario == "power-presentation")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                PowerPresentationProbe.Install();
            }
            else if (scenario == "domain-revival")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                DomainRevivalProbe.Install();
            }
            else if (scenario == "enemy-matrix-mvp")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                EnemyMatrixProbe.Install();
            }
            else if (scenario == "enemy-exploration")
            {
                DevelopmentBootstrap.Install(installDriver: false);
                EnemyExplorationProbe.Install();
            }
        }
#endif
        Core.PatchPlan.Commit();
        GD.Print("[Volibear] PATCH_PLAN ready=true");
        var version = typeof(ModEntry).Assembly.GetName().Version?.ToString(3) ?? "unknown";
        GD.Print($"[Volibear] LOAD_OK version={version} target={Core.SupportedGameBuild.TargetLabel} {Core.SupportedGameBuild.LastCheckSummary}");
    }
}
