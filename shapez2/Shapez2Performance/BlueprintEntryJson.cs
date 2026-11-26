using System;
using System.Collections.Generic;
using Game.Core.Blueprint;
using Game.Core.Blueprint.Importer;
using Game.Core.Blueprint.Serialization;
using Game.Core.Coordinates;
using Newtonsoft.Json;

namespace Shapez2Performance;

internal static class BlueprintEntryJson
{
    private const string TypeProperty = "$type";
    private const string EntriesProperty = "Entries";
    private const string BuildingsType = "Building";
    private const string IslandsType = "Island";
    private static readonly WireType BlueprintType = new(typeof(SerializableBlueprint));
    private static readonly WireType IslandEntry = new(typeof(SerializableIslandEntry));
    private static readonly WireType BuildingEntry = new(typeof(SerializableBuildingEntry));
    private static readonly WireType IslandArray = new(typeof(SerializableIslandEntry[]));
    private static readonly WireType BuildingArray = new(typeof(SerializableBuildingEntry[]));

    private sealed class WireType
    {
        private readonly string _simple;
        private readonly string _qualified;

        internal WireType(Type type)
        {
            _simple = $"{type.FullName}, {type.Assembly.GetName().Name}";
            _qualified = type.AssemblyQualifiedName!;
        }

        internal bool Matches(string value) => value == _simple || value == _qualified;
    }

    internal static void Write(JsonTextWriter json, IAnnotatedBlueprint blueprint, int version)
    {
        json.WriteStartObject();
        WriteInt(json, "V", version);
        json.WritePropertyName("BP");
        if (blueprint is AnnotatedBuildingBlueprint buildings)
        {
            WriteBuildings(json, buildings.BuildingBlueprint);
        }
        else
        {
            StartBlueprint(json, IslandsType);
            foreach (var entry in ((AnnotatedIslandBlueprint)blueprint).IslandBlueprint.Entries)
            {
                json.WriteStartObject();
                WritePosition(json, entry.Chunk_L.x, entry.Chunk_L.y, entry.Chunk_L.z, "Z", (int)entry.Rotation.Value, entry.Definition.Id.Name);
                WriteBytes(json, "S", entry.Configuration);
                if (entry.BuildingBlueprint is { } content)
                {
                    json.WritePropertyName("B");
                    WriteBuildings(json, content);
                }
                json.WriteEndObject();
            }
            EndBlueprint(json);
        }
        json.WriteEndObject();
    }

    private static void WriteBuildings(JsonTextWriter json, BuildingBlueprint blueprint)
    {
        StartBlueprint(json, BuildingsType);
        foreach (var entry in blueprint.Entries)
        {
            json.WriteStartObject();
            WritePosition(json, entry.Tile_L.x, entry.Tile_L.y, entry.Tile_L.z, "L", (int)entry.Rotation.Value, entry.Definition.Id.Name);
            WriteBytes(json, "C", entry.AdditionalConfigData);
            json.WriteEndObject();
        }
        EndBlueprint(json);
    }

    private static void StartBlueprint(JsonTextWriter json, string type)
    {
        json.WriteStartObject();
        json.WritePropertyName(TypeProperty);
        json.WriteValue(type);
        json.WritePropertyName(EntriesProperty);
        json.WriteStartArray();
    }

    private static void EndBlueprint(JsonTextWriter json)
    {
        json.WriteEndArray();
        json.WriteEndObject();
    }

    private static void WritePosition(JsonTextWriter json, int x, int y, short layer, string layerProperty, int rotation, string type)
    {
        if (x != 0) WriteInt(json, "X", x);
        if (y != 0) WriteInt(json, "Y", y);
        if (layer != 0) WriteInt(json, layerProperty, layer);
        if (rotation != 0) WriteInt(json, "R", rotation);
        json.WritePropertyName("T");
        json.WriteValue(type);
    }

    private static void WriteInt(JsonTextWriter json, string name, int value)
    {
        json.WritePropertyName(name);
        json.WriteValue(value);
    }

    private static void WriteBytes(JsonTextWriter json, string name, byte[]? data)
    {
        if (data == null)
            return;
        json.WritePropertyName(name);
        json.WriteValue(data);
    }

    internal static bool TryRead(JsonTextReader json, GameVersion minimum, GameVersion maximum, BlueprintCandidate destination)
    {
        var reader = new Reader(json);
        try
        {
            if (!reader.Read(minimum, maximum, out GameVersion version))
                return false;
            destination.UpgradeVersion(version);
            destination.Islands.AddRange(reader.Islands);
            destination.Buildings.AddRange(reader.Buildings);
            return true;
        }
        catch (Exception error) when (error is JsonException or ArgumentException or FormatException or OverflowException)
        {
            return false;
        }
    }

    private sealed class Reader
    {
        private readonly JsonTextReader _json;
        private readonly Dictionary<string, BuildingDefinitionId> _definitions = new(StringComparer.Ordinal);
        internal readonly List<IslandCandidateData> Islands = new();
        internal readonly List<BuildingCandidateData> Buildings = new();

        internal Reader(JsonTextReader json) => _json = json;

        internal bool Read(GameVersion minimum, GameVersion maximum, out GameVersion version)
        {
            Expect(JsonToken.StartObject);
            ReadFirstProperty("V", BlueprintType);
            version = (GameVersion)ReadInt();
            if (version < minimum || version > maximum)
                return false;
            ExpectProperty("BP");
            Expect(JsonToken.StartObject);
            ExpectProperty(TypeProperty);
            string type = ReadString();
            ExpectProperty(EntriesProperty);
            if (type != BuildingsType && type != IslandsType)
                return false;
            bool wrapped = ReadEntriesStart(type == IslandsType ? IslandArray : BuildingArray);
            if (type == BuildingsType)
                ReadBuildings(null);
            else
                while (NextEntry())
                    ReadEntry(Islands.Count, isIsland: true);
            ReadEntriesEnd(wrapped);
            Expect(JsonToken.EndObject);
            return !_json.Read();
        }

        private void ReadBuildings(int? parent)
        {
            while (NextEntry())
                ReadEntry(parent, isIsland: false);
        }

        private bool NextEntry()
        {
            if (_json.Read() && _json.TokenType == JsonToken.EndArray)
                return false;
            Check(JsonToken.StartObject);
            return true;
        }

        private void ReadEntry(int? parent, bool isIsland)
        {
            int x = 0, y = 0, layer = 0, rotation = 0;
            string? definition = null;
            byte[]? data = null;
            int seen = 0;
            bool firstProperty = true;
            while (_json.Read() && _json.TokenType == JsonToken.PropertyName)
            {
                string property = (string)_json.Value!;
                if (firstProperty)
                {
                    firstProperty = false;
                    if (property == TypeProperty)
                    {
                        RequireType(isIsland ? IslandEntry : BuildingEntry);
                        continue;
                    }
                }
                int field = property switch
                {
                    "X" => 1, "Y" => 2, "R" => 4, "T" => 8,
                    "L" when !isIsland => 16, "Z" when isIsland => 16,
                    "C" => 32, "S" when isIsland => 64, "B" when isIsland => 128,
                    _ => throw Unexpected(),
                };
                if ((seen & field) != 0)
                    throw Unexpected();
                seen |= field;
                switch (field)
                {
                    case 1: x = ReadInt(); break;
                    case 2: y = ReadInt(); break;
                    case 4: rotation = ReadInt(); break;
                    case 8: definition = ReadString(); break;
                    case 16: layer = ReadInt(); break;
                    case 32:
                        byte[]? config = _json.ReadAsBytes();
                        if (!isIsland) data = config;
                        break;
                    case 64: data = _json.ReadAsBytes(); break;
                    case 128: ReadNestedBuildings(parent); break;
                }
            }
            Check(JsonToken.EndObject);
            if (definition == null)
                throw Unexpected();
            var angle = new GridRotation((byte)rotation);
            if (isIsland)
            {
                var transform = new LocalChunkTransform(new ChunkVector(x, y, checked((short)layer)), angle);
                Islands.Add(new IslandCandidateData(new IslandDefinitionId(definition), transform, data));
            }
            else
            {
                if (!_definitions.TryGetValue(definition, out var id))
                    _definitions.Add(definition, id = new BuildingDefinitionId(definition));
                var transform = new LocalTileTransform(new TileVector(x, y, (short)layer), angle);
                Buildings.Add(new BuildingCandidateData(id, transform, data, parent));
            }
        }

        private void ReadNestedBuildings(int? parent)
        {
            if (_json.Read() && _json.TokenType == JsonToken.Null)
                return;
            Check(JsonToken.StartObject);
            if (!_json.Read())
                throw Unexpected();
            if (_json.TokenType == JsonToken.PropertyName && Equals(_json.Value, TypeProperty))
            {
                if (ReadString() != BuildingsType || !_json.Read())
                    throw Unexpected();
            }
            Check(JsonToken.PropertyName);
            if (!Equals(_json.Value, EntriesProperty))
                throw Unexpected();
            bool wrapped = ReadEntriesStart(BuildingArray);
            ReadBuildings(parent);
            ReadEntriesEnd(wrapped);
        }

        private bool ReadEntriesStart(WireType type)
        {
            if (!_json.Read())
                throw Unexpected();
            if (_json.TokenType == JsonToken.StartArray)
                return false;
            Check(JsonToken.StartObject);
            ExpectProperty(TypeProperty);
            RequireType(type);
            ExpectProperty("$values");
            Expect(JsonToken.StartArray);
            return true;
        }

        private void ReadEntriesEnd(bool wrapped)
        {
            if (wrapped)
                Expect(JsonToken.EndObject);
            Expect(JsonToken.EndObject);
        }

        private void ReadFirstProperty(string name, WireType type)
        {
            Expect(JsonToken.PropertyName);
            if (Equals(_json.Value, TypeProperty))
            {
                RequireType(type);
                ExpectProperty(name);
            }
            else if (!Equals(_json.Value, name))
                throw Unexpected();
        }

        private void RequireType(WireType type)
        {
            if (!type.Matches(ReadString()))
                throw Unexpected();
        }

        private int ReadInt()
        {
            Expect(JsonToken.Integer);
            if (_json.Value is not long value)
                throw Unexpected();
            return checked((int)value);
        }

        private string ReadString()
        {
            Expect(JsonToken.String);
            return (string)_json.Value!;
        }

        private void ExpectProperty(string name)
        {
            Expect(JsonToken.PropertyName);
            if (!Equals(_json.Value, name))
                throw Unexpected();
        }

        private void Expect(JsonToken type)
        {
            if (!_json.Read())
                throw Unexpected();
            Check(type);
        }

        private void Check(JsonToken type)
        {
            if (_json.TokenType != type)
                throw Unexpected();
        }

        private static JsonException Unexpected() => new JsonException("Blueprint uses a different JSON layout.");
    }
}
