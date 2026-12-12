using System.Reflection;
using ArenaMode.Compat;
using ArenaMode.Session;
using ArenaMode.Shared;
using Harmony = HarmonyLib.Harmony;
using Mono.Cecil;
using Mono.Cecil.Cil;
using pitTeam.Modules;

internal static class ClientContractChecks
{
    internal static async Task Verify(string file, Version serverVersion, Action<bool, string> check)
    {
        using var assembly = AssemblyDefinition.ReadAssembly(file);
        Version version = assembly.Name.Version;
        bool explicitRoster = version >= PitFireTeamVersions.ExplicitRosterVersion;
        check(version == serverVersion, "Released PFT client and server versions must match.");
        check(version.Major >= 1 && PitFireTeamVersions.VerifiedAssemblyVersions.Contains(version),
            "Exact reviewed modern PFT release pair.");
        if (explicitRoster)
            VerifyCompanionSpawns(assembly.MainModule.GetType("pitTeam.Patches.BotsControllerPatch"), version, check);
        var plugin = assembly.MainModule.GetType("pitTeam.pitFireTeam").CustomAttributes.Single(attribute => attribute.AttributeType.FullName == "BepInEx.BepInPlugin");
        check((string)plugin.ConstructorArguments[0].Value == "xyz.pit.fireteam"
            && (string)plugin.ConstructorArguments[2].Value == version.ToString(3), "Exact released plugin GUID/version.");
        foreach ((string type, string method, string result, string[] parameters) in new[]
        {
            ("pitTeam.Modules.PmcKarmaRuntime", "BeginRaid", "System.Void", new[] { "System.Boolean" }),
            ("pitTeam.Modules.PmcKarmaRuntime", "Send", "System.Void", new[] { "pitTeam.Shared.PmcKarmaReport", "EFT.Player" }),
            ("pitTeam.Modules.FriendlyEncounterPenaltyRuntime", "SendKillReport", "System.Threading.Tasks.Task", version >= new Version(1, 1, 0, 0)
                ? new[] { "System.String", "System.String", "System.String", "System.Int64", "System.String", "System.Boolean" }
                : new[] { "System.String", "System.String", "System.String", "System.Int64", "System.String" }),
            ("pitTeam.Modules.GiveGearInsurance", "Cancel", "System.Void", new[] { "EFT.IEftSession", "EFT.Profile", "System.Collections.Generic.IEnumerable`1<System.String>" }),
            ("pitTeam.Modules.GiveGearInsurance", "Track", "System.Void", new[] { "EFT.IEftSession", "EFT.Player", "EFT.BotOwner", "System.Collections.Generic.IEnumerable`1<System.String>" }),
            ("pitTeam.Modules.FollowerInsuranceRaidReports", "Prepare", "pitTeam.Modules.FollowerInsuranceRaidReports/Report", new[] { "System.String" }),
            ("pitTeam.Modules.FollowerInsuranceRaidReports", "Complete", "System.Void", Array.Empty<string>()),
            ("pitTeam.Modules.FollowerInsuranceRaidReports/Report", "Send", "System.String", new[] { "System.String" }),
            // Existing physical round lifecycle seams, checked against 1.0 bytes.
            ("pitTeam.Modules.BossPlayers", "RemoveBossPlayer", "System.Boolean", new[] { "System.String", "System.Boolean" }),
            ("pitTeam.Modules.BossPlayers", "RemoveFollower", "System.Void", new[] { "EFT.BotOwner", "pitTeam.Components.pitAIBossPlayer" }),
            ("pitTeam.Modules.BossPlayers", "AddPlayerAsBoss", "pitTeam.Components.pitAIBossPlayer", new[] { "EFT.Player", "EFT.BotsController" }),
            ("pitTeam.Components.BotFollowerPlayer", "Dismiss", "System.Void", new[] { "System.Boolean" }),
            ("pitTeam.Components.pitAIBossPlayer", "UnhookFollowerDeath", "System.Void", new[] { "EFT.BotOwner" }),
            ("pitTeam.Patches.BotsControllerPatch", "CreateFollowerProfiles", "System.Threading.Tasks.Task`1<System.Collections.Generic.Dictionary`2<System.String,EFT.Profile>>", explicitRoster
                ? new[] { "pitTeam.Components.pitAIBossPlayer", "System.String[]" } : new[] { "pitTeam.Components.pitAIBossPlayer" }),
            ("pitTeam.Patches.BotsControllerPatch", "SpawnGroupBots", "System.Threading.Tasks.Task", explicitRoster
                ? new[] { "pitTeam.Components.pitAIBossPlayer", "System.Collections.Generic.IReadOnlyList`1<System.String>" } : new[] { "pitTeam.Components.pitAIBossPlayer" }),
        })
        {
            var target = assembly.MainModule.GetType(type);
            check(target != null && target.Methods.Count(candidate => candidate.Name == method && candidate.ReturnType.FullName == result
                && candidate.Parameters.Select(parameter => parameter.ParameterType.FullName).SequenceEqual(parameters)) == 1,
                "PFT " + version + " client contract: " + type + "." + method);
        }
        if (explicitRoster)
        {
            var controller = assembly.MainModule.GetType("pitTeam.Patches.BotsControllerPatch");
            var leader = controller.Properties.Single(property => property.Name == "LocalRaidLeader");
            check(leader.PropertyType.FullName == "pitTeam.Components.pitAIBossPlayer"
                && leader.GetMethod.IsStatic && leader.GetMethod.IsAssembly && leader.SetMethod.IsAssembly,
                "Local leader has exact internal static accessors.");
            var cache = controller.Fields.Single(field => field.Name == "FollowerCreationTasks");
            check(cache.IsPrivate && cache.IsStatic && cache.IsInitOnly
                && cache.FieldType.FullName == "System.Collections.Generic.Dictionary`2<System.String,System.ValueTuple`2<System.String[],System.Threading.Tasks.Task`1<System.Collections.Generic.Dictionary`2<System.String,EFT.Profile>>>>",
                "Follower cache retains both exact accounts and task.");
            check(controller.Methods.Single(method => method.Name == "CreateFollowerProfiles").IsPrivate
                && controller.Methods.Single(method => method.Name == "SpawnGroupBots").IsAssembly,
                "Follower entry point visibility is exact.");
            check(controller.Methods.Any(method => method.Name == "ClearPrefetchedFollowerProfiles"
                && method.IsStatic && method.IsAssembly && method.ReturnType.FullName == "System.Void" && method.Parameters.Count == 0),
                "Stop cleanup can clear prefetched profiles.");
            var dispatch = assembly.MainModule.GetType("pitTeam.Patches.BotsEventsControllerSpawnPatch")
                .Methods.Single(method => method.Name == "SpawnFollowers");
            check(dispatch.IsPrivate && dispatch.IsStatic && dispatch.ReturnType.FullName == "System.Threading.Tasks.Task"
                && dispatch.Parameters.Count == 0, "Deferred initial dispatch must supply a non-null Task.");
        }
        foreach ((string type, string field, string fieldType) in new[]
        {
            ("pitTeam.Modules.BossPlayers", "_followers", "System.Collections.Generic.List`1<pitTeam.Components.BotFollowerPlayer>"),
            ("pitTeam.Modules.BossPlayers", "_followersByProfileId", "System.Collections.Generic.Dictionary`2<System.String,pitTeam.Components.BotFollowerPlayer>"),
            ("pitTeam.Components.pitAIBossPlayer", "realPlayer", "EFT.Player"),
            ("pitTeam.Patches.BotsControllerPatch", "Controller", "EFT.BotsController"),
            ("pitTeam.Modules.FollowerInsuranceRaidReports/Report", "Finished", "System.Threading.Tasks.TaskCompletionSource`1<System.Boolean>"),
        })
            check(assembly.MainModule.GetType(type).Fields.Any(candidate => candidate.Name == field && candidate.FieldType.FullName == fieldType), "Client field: " + type + "." + field);

        check(PitFireTeamReportGuard.AdmissionProblem(false, "optional absent") == null
            && PitFireTeamReportGuard.AdmissionProblem(true, "missing capture boundary") != null,
            "Missing modern report guards reject solo Arena too; absent/legacy PFT is unaffected.");
        PitFireTeamReportGuard.Configure(Assembly.GetExecutingAssembly(), new Harmony("arena.pft100.client-fixture"));
        check(PitFireTeamReportGuard.AdmissionProblem(true, "ignored") == null, "Valid modern report guard permits selection.");
        PmcKarmaRuntime.BeginRaid();
        PmcKarmaRuntime.Capture();
        GiveGearInsurance.Cancel(null!, new(), []);
        var ordinary = FollowerInsuranceRaidReports.Prepare("ordinary");
        check(PmcKarmaRuntime.Sent == 1 && GiveGearInsurance.LocalMutations == 1, "Ordinary PMC/Scav karma and local insurance unchanged.");
        ArenaServerClient.HasPendingArm = true;
        PmcKarmaRuntime.BeginRaid();
        ArenaServerClient.HasPendingArm = false;
        ArenaSession.IsActive = true;
        check(PitFireTeamReportGuard.SuppressAutomaticReportCapture, "Solo Arena also suppresses legacy progress/recruit capture before its async worker.");
        PmcKarmaRuntime.Capture();
        GiveGearInsurance.Cancel(null!, new(), []);
        GiveGearInsurance.Track(null!, new(), new(), []);
        await FriendlyEncounterPenaltyRuntime.SendKillReport("", "", "", 0, "");
        FollowerInsuranceRaidReports.Complete();
        var protectedReport = FollowerInsuranceRaidReports.Prepare("arena");
        check(PmcKarmaRuntime.Sent == 1 && GiveGearInsurance.LocalMutations == 1 && FriendlyEncounterPenaltyRuntime.Sent == 0
            && FollowerInsuranceRaidReports.Completed == 0, "All new Arena queue entries/local insurance mutation are suppressed after pending-arm clears.");
        check(GiveGearInsurance.Tracked == 0, "Arena gifts cannot be retained for a delayed EndRaid insurance cancellation.");
        check(protectedReport.Finished.Task.IsCompletedSuccessfully, "Suppressed report completes PFT's local barrier.");
        ArenaSession.IsActive = false;
        GiveGearInsurance.Cancel(null!, new(), []);
        check(GiveGearInsurance.LocalMutations == 2, "Post-Arena deliberate menu insurance work is not held by the automatic-report latch.");
        check(GiveGearInsurance.LastReport.Send("menu insurance") == "ordinary", "Menu insurance response and local mutation remain one transaction.");
        ArenaServerClient.HasPendingEnd = true;
        PitFireTeamCompat.PersistenceSuppressionActive = true;
        PmcKarmaRuntime.BeginRaid(); // ordinary next raid resets even a prior finalization latch
        check(!PitFireTeamReportGuard.SuppressAutomaticReportCapture, "Ordinary next raid releases legacy progress/recruit capture.");
        PmcKarmaRuntime.Capture();
        string suppressed = protectedReport.Send("late");
        check(PmcKarmaRuntime.Sent == 2 && suppressed.Contains("\"err\":0") && FollowerInsuranceRaidReports.Sent == 1,
            "New ordinary raid resumes; an old Arena report remains suppressed by identity.");
        check(ordinary.Send("ordinary") == "ordinary" && FollowerInsuranceRaidReports.Sent == 2,
            "Previously captured ordinary report is never reclassified by current Arena scope.");
        ArenaServerClient.HasPendingEnd = false;
        PitFireTeamCompat.PersistenceSuppressionActive = false;
        PitFireTeamReportGuard.RollbackConfiguration();
        check(PitFireTeamReportGuard.AdmissionProblem(true, "later adapter rollback") != null,
            "An adapter rollback cannot leave modern solo Arena admitted without report hooks.");
    }

    // In 1.1.3 ActivateBotAtPosition survives on the debug path. Follow the
    // async delegates actually referenced by each entry, independent of the
    // compiler's display-class numbering. An orphaned helper proves nothing.
    private static void VerifyCompanionSpawns(TypeDefinition controller, Version version, Action<bool, string> check)
    {
        bool saved = version >= PitFireTeamVersions.SavedFollowerVersion;
        string hook = saved ? "SpawnSavedFollower" : "ActivateBotAtPosition";
        var activation = controller.Methods.Single(m => m.Name == hook);
        foreach (string entry in new[] { "SpawnBossFollower", "SpawnGroupBots" })
        {
            var dispatch = MoveNext(controller.Methods.Single(m => m.Name == entry));
            var calls = dispatch.Body.Instructions.Where(i => i.OpCode.Code == Code.Ldftn)
                .Select(i => i.Operand).OfType<MethodDefinition>()
                .Where(m => m.ReturnType.FullName == "System.Threading.Tasks.Task"
                    && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == "EFT.Profile")
                .SelectMany(m => MoveNext(m).Body.Instructions)
                .Where(i => i.OpCode.Code is Code.Call or Code.Callvirt && i.Operand is MethodReference method
                    && method.DeclaringType.FullName == controller.FullName
                    && method.Name is "SpawnSavedFollower" or "ActivateBotAtPosition").ToArray();
            check(calls.Length == 1 && calls[0].Operand == activation, $"PFT {version} {entry} bypasses Arena's {hook} hook.");
        }
        if (!saved) return;

        string[] parameters = [
            "EFT.BotsController", "BotCreatorClient", "BotCreationData", "EFT.Profile", "PositionNote", "BotZone",
            "pitTeam.Components.pitAIBossPlayer", "EFT.EPlayerSide", "System.Boolean",
            "System.Func`3<EFT.BotOwner,BotZone,BotsGroup>", "System.Func`2<EFT.BotOwner,pitTeam.Components.BotFollowerPlayer>",
            "System.Threading.CancellationToken"
        ];
        check(activation.IsPrivate && activation.IsStatic && !activation.HasGenericParameters
            && activation.ReturnType.FullName == "System.Threading.Tasks.Task"
            && activation.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(parameters)
            && activation.Parameters.Select(p => p.Name).SequenceEqual(["controller", "creator", "data", "profile",
                "position", "zone", "leader", "side", "nativeGroup", "getGroup", "attach", "cancellationToken"]),
            "SpawnSavedFollower must have the exact private static saved-companion signature.");
        VerifySavedFollower(MoveNext(activation), check);
    }

    private static MethodDefinition MoveNext(MethodDefinition method)
    {
        var attribute = method.CustomAttributes.Single(a =>
            a.AttributeType.FullName == "System.Runtime.CompilerServices.AsyncStateMachineAttribute");
        var state = (TypeReference)attribute.ConstructorArguments[0].Value;
        return state.Resolve().Methods.Single(m => m.Name == "MoveNext");
    }

    // The saved path yields before charging, owns its failure debit, and sends
    // a linked token through raw CreateBot. Check both captured callbacks as
    // well, since a completed Task alone does not establish a registered actor.
    private static void VerifySavedFollower(MethodDefinition spawn, Action<bool, string> check)
    {
        var body = spawn.Body.Instructions;
        var yield = Call(spawn, "System.Threading.Tasks.Task", "Yield");
        var marker = Call(spawn, "pitTeam.Modules.BossPlayers", "ShallBeFollower");
        var create = Call(spawn, "BotCreatorClient", "CreateBot");
        check(((MethodReference)create.Operand).FullName ==
            "System.Threading.Tasks.Task BotCreatorClient::CreateBot(EFT.Profile,PositionNote,System.Action`1<EFT.BotOwner>,System.Boolean,System.Threading.CancellationToken)",
            "Saved follower must use the exact native CreateBot overload.");
        var charges = body.Where(i => i.OpCode.Code == Code.Stfld && Counter(i)).ToArray();
        check(charges.Length == 2 && Adjusts(charges[0], Code.Add) && Adjusts(charges[1], Code.Sub)
            && yield.Offset < marker.Offset && marker.Offset < charges[0].Offset
            && charges[0].Offset < create.Offset && create.Offset < charges[1].Offset
            && body.Any(i => i.Offset > charges[0].Offset && i.Offset < create.Offset
                && i.OpCode.Code == Code.Stfld && i.Operand is FieldReference { Name: "pendingCount" }
                && i.Previous.OpCode.Code == Code.Ldc_I4_1)
            && body.Any(i => i.OpCode.Code == Code.Ldfld && i.Operand is FieldReference { Name: "pendingCount" }
                && i.Next.OpCode.Code is Code.Brfalse or Code.Brfalse_S && i.Next.Operand == charges[1].Next)
            && spawn.Body.ExceptionHandlers.Any(h => h.HandlerType == ExceptionHandlerType.Finally
                && h.HandlerStart.Offset <= charges[1].Offset && charges[1].Offset < h.HandlerEnd.Offset),
            "PFT must charge once after yield and marker, then debit only a pending charge in finally.");
        var creationInputs = body.Where(i => i.Offset > charges[0].Offset && i.Offset < create.Offset
            && i.OpCode.Code == Code.Ldfld).Select(i => (FieldReference)i.Operand)
            .Where(f => f.FieldType.FullName is "BotCreatorClient" or "EFT.Profile" or "PositionNote").Select(f => f.Name);
        check(creationInputs.SequenceEqual(["creator", "profile", "position"]),
            "Raw creation must use the supplied creator, profile and PositionNote.");

        const string source = "System.Threading.CancellationTokenSource";
        var link = Call(spawn, source, "CreateLinkedTokenSource");
        var token = Call(spawn, source, "get_Token");
        var cancel = Call(spawn, source, "Cancel");
        check(link.Previous.Previous.Operand is FieldReference { Name: "cancellationToken" }
            && link.Offset < token.Offset && token.Offset < yield.Offset && create.Offset < cancel.Offset
            && link.Next.OpCode.Code == Code.Stfld && link.Next.Operand == token.Previous.Operand
            && link.Next.Operand == cancel.Previous.Operand && token.Next.OpCode.Code == Code.Stfld
            && create.Previous.OpCode.Code == Code.Ldfld && create.Previous.Operand == token.Next.Operand,
            "Saved follower must link the supplied cancellation token, pass it to CreateBot and cancel on failure.");

        var created = OwnerCallback(spawn, create);
        var prepare = Call(created, "BotCreatorClient", "method_3");
        var prepared = OwnerCallback(created, prepare);
        var activate = Call(prepared, "EFT.BotSpawner", "ActivateBotCallback");
        check(((MethodReference)prepare.Operand).FullName ==
                "System.Void BotCreatorClient::method_3(BotZone,EFT.BotOwner,System.Action`1<EFT.BotOwner>,System.Func`3<EFT.BotOwner,BotZone,BotsGroup>)"
            && ((MethodReference)activate.Operand).FullName ==
                "System.Void EFT.BotSpawner::ActivateBotCallback(EFT.BotOwner,BotCreationData,System.Action`1<EFT.BotOwner>,System.Boolean,System.Diagnostics.Stopwatch)",
            "Raw follower callback must prepare and activate through the exact native overloads.");
        check(prepared.Body.Instructions.Any(i => i.Offset < activate.Offset && Counter(i))
            && prepared.Body.Instructions.Any(i => i.Offset > activate.Offset && Counter(i))
            && prepared.Body.Instructions.Any(i => i.Offset > activate.Offset && i.OpCode.Code == Code.Stfld
                && i.Operand is FieldReference { Name: "pendingCount" }
                && i.Previous.OpCode.Code == Code.Ceq && i.Previous.Previous.OpCode.Code == Code.Ldc_I4_0
                && i.Previous.Previous.Previous.OpCode.Code == Code.Clt),
            "Saved follower callback must observe the native counter around activation and track the outstanding charge.");

        static Instruction Call(MethodDefinition owner, string type, string name) =>
            owner.Body.Instructions.Single(i => i.OpCode.Code is Code.Call or Code.Callvirt
                && i.Operand is MethodReference target && target.DeclaringType.FullName == type && target.Name == name);
        static MethodDefinition OwnerCallback(MethodDefinition owner, Instruction call) =>
            owner.Body.Instructions.Where(i => i.Offset < call.Offset && i.OpCode.Code == Code.Ldftn).Select(i => i.Operand)
                .OfType<MethodDefinition>().Single(m => m.ReturnType.FullName == "System.Void"
                    && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == "EFT.BotOwner");
        static bool Counter(Instruction i) => i.Operand is FieldReference { Name: "_inSpawnProcess",
            DeclaringType.FullName: "EFT.BotSpawner" };
        static bool Adjusts(Instruction store, Code operation) => store.Previous.OpCode.Code == operation
            && store.Previous.Previous.OpCode.Code == Code.Ldc_I4_1 && Counter(store.Previous.Previous.Previous);
    }
}
