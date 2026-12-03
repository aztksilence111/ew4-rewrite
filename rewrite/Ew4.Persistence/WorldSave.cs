using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Runtime.InteropServices;
using Ew4.Core;

namespace Ew4.Persistence;

public sealed record SaveReadLimits(int MaximumBytes = 256 * 1024 * 1024, int MaximumDepth = 64);

public static class WorldSave
{
    public const int Version = 9;
    private const string Format = "ew4.rewrite.save";
    internal static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver {
            Modifiers = { info => {
                if (info.Type == typeof(PlayerAccount))
                    info.Properties.Single(p => p.Name == "commanderBases").ShouldSerialize = (_, value) => value != null;
                if (info.Type == typeof(WorldState)) {
                    info.Properties.Single(p => p.Name == "commanderBattleRecords").ShouldSerialize =
                        (_, value) => value is IReadOnlyDictionary<string, CommanderBattleRecord> records && records.Count > 0;
                    info.Properties.Single(p => p.Name == "armyCapacity").ShouldSerialize = (_, value) => value != null;
                    info.Properties.Single(p => p.Name == "unitLayers").ShouldSerialize = (_, value) => value != null;
                    info.Properties.Single(p => p.Name == "construction").ShouldSerialize = (_, value) => value != null;
                    info.Properties.Single(p => p.Name == "story").ShouldSerialize = (_, value) => value != null;
                    info.Properties.Single(p => p.Name == "retiredScenarioUnits").ShouldSerialize = (_, value) => ((IReadOnlyList<string>)value!).Count > 0;
                    info.Properties.Single(p => p.Name == "spawnedScenarioUnits").ShouldSerialize = (_, value) => ((IReadOnlyList<string>)value!).Count > 0;
                    info.Properties.Single(p => p.Name == "demands").ShouldSerialize = (_, value) => value != null;
                    info.Properties.Single(p => p.Name == "diplomacyAdjustments").ShouldSerialize = (_, value) => value != null;
                }
                if (info.Type == typeof(FactionState)) {
                    info.Properties.Single(p => p.Name == "capital").ShouldSerialize = (_, value) => value != null;
                    info.Properties.Single(p => p.Name == "homelandBuildings").ShouldSerialize = (_, value) => value != null;
                    info.Properties.Single(p => p.Name == "turnSummary").ShouldSerialize = (_, value) => value != null;
                }
                if (info.Type == typeof(DemandRules)) {
                    // A save without these weights keeps its original probability formula.
                    info.CreateObject = () => new DemandRules { Pressure = null };
                    info.Properties.Single(p => p.Name == "pressure").ShouldSerialize = (_, value) => value != null;
                }
                if (info.Type == typeof(DemandState))
                    info.Properties.Single(p => p.Name == "initialCommanders").ShouldSerialize = (_, value) => value != null;
                if (info.Type == typeof(CommanderRuntime)) {
                    info.Properties.Single(p => p.Name == "definitionId").ShouldSerialize = (_, value) => value != null;
                    info.Properties.Single(p => p.Name == "displayName").ShouldSerialize = (_, value) => value != null;
                }
                if (info.Type == typeof(ScenarioCommanderTemplate))
                    info.Properties.Remove(info.Properties.Single(p => p.Name == "extensions"));
                if (info.Type == typeof(CellState)) {
                    info.Properties.Single(p => p.Name == "incomeAdjustment").ShouldSerialize = (_, value) => value != null;
                    foreach (string name in new[] { "buildingConstructionTurns", "buildingRecruitsThisTurn" })
                        info.Properties.Single(p => p.Name == name).ShouldSerialize = (_, value) => (int)value! != 0;
                }
                if (info.Type == typeof(ModBuildingLevel))
                    info.Properties.Single(p => p.Name == "constructionTurns").ShouldSerialize = (_, value) => (int)value! != 0;
                if (info.Type == typeof(UnitLayerProfile)) {
                    info.Properties.Single(p => p.Name == "targetCategories").ShouldSerialize = (_, value) => value != null;
                    info.Properties.Single(p => p.Name == "movementCost").ShouldSerialize = (_, value) => (int)value! != 1;
                }
                if (info.Type == typeof(ModBuildingDefinition)) {
                    info.Properties.Single(p => p.Name == "recruitmentPerTurn").ShouldSerialize = (_, value) => (int)value! != 0;
                    info.Properties.Single(p => p.Name == "builderKeepsMovement").ShouldSerialize = (_, value) => (bool)value!;
                }
                if (info.Type == typeof(ModBuildingRecruit))
                    info.Properties.Single(p => p.Name == "buildingKinds").ShouldSerialize = (_, value) => value != null;
                if (info.Type == typeof(ModConstructionRules))
                    info.Properties.Single(p => p.Name == "recruitment").ShouldSerialize = (_, value) => value != null;
                if (info.Type == typeof(Combatant)) {
                    info.Properties.Single(p => p.Name == "attributeModifiers").ShouldSerialize = (_, value) => value != null;
                    foreach (string name in new[] { "maximumHealth", "maximumRange", "foodExempt", "ignoreTerrain", "ruleLocation", "tactical", "groundMobile", "orderCombat", "terrainEvasion", "buildingEvasion" })
                        info.Properties.Remove(info.Properties.Single(p => p.Name == name));
                }
                if (info.Type == typeof(WorldState))
                    info.Properties.Single(p => p.Name == "pendingOrderAction").ShouldSerialize = (_, value) => value != null;
                if (info.Type == typeof(PlayerAccount))
                    info.Properties.Single(p => p.Name == "commanderRecords").ShouldSerialize =
                        (_, value) => value is IReadOnlyDictionary<string, CommanderRecord> records && records.Count > 0;
                if (info.Type == typeof(PlayerAccount))
                    info.Properties.Single(p => p.Name == "conquestVictories").ShouldSerialize =
                        (_, value) => value is IReadOnlyList<ConquestVictory> victories && victories.Count > 0;
                if (info.Type == typeof(UnitState)) {
                    info.Properties.Single(p => p.Name == "orderOrigin").ShouldSerialize = (_, value) => value != null;
                    info.Properties.Single(p => p.Name == "movedThisTurn").ShouldSerialize = (_, value) => (bool)value!;
                    info.Properties.Single(p => p.Name == "attackedThisTurn").ShouldSerialize = (_, value) => (bool)value!;
                    info.Properties.Single(p => p.Name == "maneuvers").ShouldSerialize = (_, value) => ((IReadOnlyList<ManeuverGrant>)value!).Count > 0;
                    info.Properties.Single(p => p.Name == "orders").ShouldSerialize = (_, value) => ((IReadOnlyList<OrderGrant>)value!).Count > 0;
                    info.Properties.Single(p => p.Name == "orderMorale").ShouldSerialize = (_, value) => ((IReadOnlyList<OrderMoraleContribution>)value!).Count > 0;
                }
                if (info.Type == typeof(UnitProfile))
                    info.Properties.Single(p => p.Name == "commanderAbility").ShouldSerialize = (_, value) => value != null;
                if (info.Type == typeof(UnitProfile))
                    info.Properties.Single(p => p.Name == "typeRules").ShouldSerialize = (_, value) => value != null;
                if (info.Type == typeof(SkillSlot))
                    info.Properties.Single(p => p.Name == "nativeEffects").ShouldSerialize = (_, value) => value != null;
                if (info.Type == typeof(ExtensionEffect))
                    info.Properties.Single(p => p.Name == "when").ShouldSerialize = (_, value) => value != null;
                if (info.Type == typeof(ScenarioEffect)) {
                    info.Properties.Single(p => p.Name == "income").ShouldSerialize = (_, value) => value != null;
                    info.Properties.Single(p => p.Name == "ready").ShouldSerialize = (_, value) => (bool)value!;
                }
                if (info.Type == typeof(MovementCell)) {
                    info.Properties.Single(p => p.Name == "barrier").ShouldSerialize = (_, value) => (TerrainBarrier)value! != TerrainBarrier.None;
                    info.Properties.Single(p => p.Name == "minimumEntryCost").ShouldSerialize = (_, value) => (int)value! != 0;
                }
            } }
        },
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    public static byte[] Encode(WorldState state)
    {
        state.Validate();
        return EncodeValidated(state);
    }
    internal static byte[] EncodeValidated(WorldState state)
    {
        using var output = new SaveBuffer();
        using (var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Encoder = Options.Encoder }))
            WriteValidated(writer, output, state);
        RuleMetrics.Count("save.encode.outputBytes", output.WrittenSpan.Length);
        return output.WrittenSpan.ToArray();
    }

    internal static void WriteValidated(Utf8JsonWriter writer, SaveBuffer output, WorldState state)
    {
        var envelope = output.BeginEnvelope(writer, Format, Version);
        using (RuleMetrics.Measure("save.encode.world")) JsonSerializer.Serialize(writer, state, Options);
        output.EndEnvelope(writer, envelope);
    }

    public static WorldState Decode(byte[] bytes, string expectedContentRevision, SaveReadLimits? limits = null)
    {
        limits ??= new();
        if (limits.MaximumBytes < 1 || limits.MaximumDepth < 1) throw new ArgumentOutOfRangeException(nameof(limits));
        if (bytes.Length > limits.MaximumBytes) throw new RuleViolation("save.size", "Save exceeds configured read budget");
        try
        {
            using var parse = RuleMetrics.Measure("save.decode.parse");
            using var doc = SaveJson.ParseOwned(bytes, limits.MaximumDepth);
            parse?.Dispose();
            CheckUnique(doc.RootElement);
            return DecodeDocument(doc.RootElement, expectedContentRevision, limits);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException
            or FormatException or OverflowException or NullReferenceException or ArgumentException)
        { throw new RuleViolation("save.malformed", "Malformed save: " + error.GetType().Name); }
    }

    // The owning decoder has parsed with the same depth limit and checked all
    // property names, including this subtree. No DOM or UTF8 copy escapes it.
    internal static WorldState DecodeDocument(JsonElement root,
        string expectedContentRevision, SaveReadLimits limits)
    {
        if (JsonMarshal.GetRawUtf8Value(root).Length > limits.MaximumBytes) throw new RuleViolation("save.size", "Save exceeds configured read budget");
        try
        {
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 4
                || root.GetProperty("format").GetString() != Format)
                throw new RuleViolation("save.format", "Unknown save format");
            if (root.GetProperty("version").GetInt32() is not (4 or 5 or 6 or 7 or 8 or Version))
                throw new RuleViolation("save.version", "Save version requires an explicit migration");
            var payloadElement = root.GetProperty("payload");
            foreach (string key in new[] { "scenarioId", "contentRevision", "width", "height", "round", "activeFaction", "revision",
                "randomState", "aiRandomState", "limits", "factions", "cells", "units", "commanders", "commanderOffers", "events", "triggeredEvents", "pendingDialogue", "queuedDialogues", "phase", "outcome" })
                if (!payloadElement.TryGetProperty(key, out _))
                    throw new RuleViolation("save.required_field", "Save payload missing " + key);
            foreach (var unit in payloadElement.GetProperty("units").EnumerateArray()) Require(unit, "objective");
            foreach (var cell in payloadElement.GetProperty("cells").EnumerateArray()) Require(cell, "blocksTerritoryExpansion");
            if (payloadElement.TryGetProperty("jurisdictions", out var jurisdictions) && jurisdictions.ValueKind != JsonValueKind.Null)
            {
                Require(jurisdictions, "cellCenters"); Require(jurisdictions, "borders");
                foreach (var border in jurisdictions.GetProperty("borders").EnumerateArray()) { Require(border, "first"); Require(border, "second"); }
            }
            foreach (var ev in payloadElement.GetProperty("events").EnumerateArray())
            {
                Require(ev, "rules");
                foreach (var rule in ev.GetProperty("rules").EnumerateArray())
                    foreach (string key in new[] { "trigger", "round", "unitId", "triggerCell", "requireCommander", "requireDifferentCamps", "effect", "factionId", "target", "value", "cell" })
                        Require(rule, key);
            }
            var payload = SaveJson.RawBytes(payloadElement);
            string expectedHash;
            using (RuleMetrics.Measure("save.decode.checksum")) expectedHash = Convert.ToHexStringLower(SHA256.HashData(payload));
            if (!string.Equals(root.GetProperty("sha256").GetString(), expectedHash, StringComparison.Ordinal))
                throw new RuleViolation("save.checksum", "Save payload checksum mismatch");
            using var deserialize = RuleMetrics.Measure("save.decode.world");
            var state = payloadElement.Deserialize<WorldState>(Options)
                ?? throw new RuleViolation("save.payload", "Save has no world state");
            deserialize?.Dispose();
            if (root.GetProperty("version").GetInt32() < 6)
                state = state with { Units = state.Units.Select(u => state.Factions.Any(f => f.Id == u.Owner && f.Human)
                    ? u with { PlayerControl = new(u.Owner, ActionRound: state.Round) } : u).ToArray() };
            state.Validate();
            if (root.GetProperty("version").GetInt32() < 8) state = PlayerAi.MigrateTasks(state);
            state = PlayerAi.Reconcile(state);
            if (state.ContentRevision != expectedContentRevision)
                throw new RuleViolation("save.content_revision", "Save content revision does not match installed data");
            return state;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException
            or FormatException or OverflowException or NullReferenceException or ArgumentException)
        {
            throw new RuleViolation("save.malformed", "Malformed save: " + error.GetType().Name);
        }
    }

    internal static void Require(JsonElement element, string key)
    {
        if (!element.TryGetProperty(key, out _)) throw new RuleViolation("save.required_field", "Save missing " + key);
    }

    internal static void CheckUnique(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new RuleViolation("save.duplicate_property", "Ambiguous JSON property");
                CheckUnique(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray()) CheckUnique(item);
    }

    public static void WriteAtomic(string path, WorldState state)
    {
        WriteAtomicBytes(path, Encode(state));
    }

    internal static void WriteAtomicBytes(string path, byte[] bytes)
    {
        string target = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(target)!;
        if (!Directory.Exists(directory)) throw new DirectoryNotFoundException(directory);
        string temporary = Path.Combine(directory, "." + Path.GetFileName(target) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            if (File.Exists(target)) File.Replace(temporary, target, target + ".bak");
            else File.Move(temporary, target);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    public static WorldState Read(string path, string expectedContentRevision, SaveReadLimits? limits = null)
    {
        limits ??= new();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (limits.MaximumBytes < 1 || stream.Length > limits.MaximumBytes)
            throw new RuleViolation("save.size", "Save exceeds configured read budget");
        var bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        return Decode(bytes, expectedContentRevision, limits);
    }
}
