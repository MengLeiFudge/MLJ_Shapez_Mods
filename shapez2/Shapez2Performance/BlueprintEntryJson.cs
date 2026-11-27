using System;
using System.Collections.Generic;
using System.IO;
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
    private static readonly WireType ByteArray = new(typeof(byte[]));

    private sealed class WireType
    {
        private readonly string _simple;
        private readonly string _qualified;

        internal WireType(Type type)
        {
            _simple = $"{type.FullName}, {type.Assembly.GetName().Name}";
            _qualified = type.AssemblyQualifiedName!;
        }

        internal bool Matches(ReadOnlySpan<char> value) => value.SequenceEqual(_simple.AsSpan()) || value.SequenceEqual(_qualified.AsSpan());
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

    internal static bool TryRead(TextReader json, GameVersion minimum, GameVersion maximum, BlueprintCandidate destination)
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
            TimingProbe.Log?.LogInfo($"[blueprint codec] 快速条目读取交给通用 JSON。{error.Message}");
            return false;
        }
    }

    private sealed class Reader
    {
        private readonly TextReader _json;
        private readonly char[] _buffer = new char[32768];
        private int _position;
        private int _length;
        private int _consumed;
        private readonly Dictionary<int, BuildingDefinitionId> _definitions = new();
        internal readonly List<IslandCandidateData> Islands = new();
        internal readonly List<BuildingCandidateData> Buildings = new();

        internal Reader(TextReader json) => _json = json;

        internal bool Read(GameVersion minimum, GameVersion maximum, out GameVersion version)
        {
            Expect('{');
            var property = Property();
            if (property.SequenceEqual(TypeProperty.AsSpan()))
            {
                RequireType(BlueprintType);
                Expect(',');
                property = Property();
            }
            if (property.SequenceEqual("V".AsSpan()))
            {
                version = (GameVersion)ReadInt();
                if (version < minimum || version > maximum)
                    return false;
                Expect(',');
                ExpectProperty("BP");
                ReadBlueprint(null, root: true);
            }
            else if (property.SequenceEqual("BP".AsSpan()))
            {
                ReadBlueprint(null, root: true);
                Expect(',');
                ExpectProperty("V");
                version = (GameVersion)ReadInt();
                if (version < minimum || version > maximum)
                    return false;
            }
            else
                throw Unexpected();
            Expect('}');
            return Peek() == -1;
        }

        private void ReadBlueprint(int? parent, bool root = false)
        {
            if (!root && Peek() == 'n')
            {
                ReadNull();
                return;
            }
            Expect('{');
            var property = Property();
            bool islands = false;
            if (property.SequenceEqual(TypeProperty.AsSpan()))
            {
                var type = ReadString();
                islands = root && type.SequenceEqual(IslandsType.AsSpan());
                if (!islands && !type.SequenceEqual(BuildingsType.AsSpan()))
                    throw Unexpected();
                Expect(',');
                property = Property();
            }
            else if (root)
                throw Unexpected();

            if (property.SequenceEqual("Icon".AsSpan()))
            {
                ReadLegacyIcon();
                Expect(',');
                property = Property();
            }
            if (!property.SequenceEqual(EntriesProperty.AsSpan()))
                throw Unexpected();

            bool wrapped = Take('{');
            if (wrapped)
            {
                ExpectProperty(TypeProperty);
                RequireType(islands ? IslandArray : BuildingArray);
                Expect(',');
                ExpectProperty("$values");
            }
            Expect('[');
            if (!Take(']'))
            {
                do
                    ReadEntry(islands ? Islands.Count : parent, islands);
                while (Take(','));
                Expect(']');
            }
            if (wrapped)
                Expect('}');
            if (Take(','))
            {
                ExpectProperty("BinaryVersion");
                ReadInt();
            }
            Expect('}');
        }

        // Some earlier exports embedded icon metadata in each nested building blueprint.
        private void ReadLegacyIcon()
        {
            if (Peek() == 'n')
            {
                ReadNull();
                return;
            }
            Expect('{');
            ExpectProperty("Data");
            Expect('[');
            if (!Take(']'))
            {
                do
                {
                    if (Peek() == 'n')
                        ReadNull();
                    else
                        ReadString();
                } while (Take(','));
                Expect(']');
            }
            Expect('}');
        }

        private void ReadEntry(int? parent, bool island)
        {
            Expect('{');
            int x = 0, y = 0, layer = 0, rotation = 0;
            BuildingDefinitionId buildingId = default;
            string? islandName = null;
            byte[]? data = null;
            int seen = 0;
            var property = Property();
            if (property.SequenceEqual(TypeProperty.AsSpan()))
            {
                RequireType(island ? IslandEntry : BuildingEntry);
                Expect(',');
                property = Property();
            }
            while (true)
            {
                if (property.Length != 1)
                    throw Unexpected();
                int field = property[0] switch
                {
                    'X' => 1, 'Y' => 2, 'R' => 4, 'T' => 8,
                    'L' when !island => 16, 'Z' when island => 16,
                    'C' => 32, 'S' when island => 64, 'B' when island => 128,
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
                    case 8:
                        if (island) islandName = ReadString().ToString();
                        else buildingId = ReadBuildingId();
                        break;
                    case 16: layer = ReadInt(); break;
                    case 32:
                        var config = ReadBytes();
                        if (!island) data = config;
                        break;
                    case 64: data = ReadBytes(); break;
                    case 128: ReadBlueprint(parent); break;
                }
                if (!Take(','))
                    break;
                property = Property();
            }
            Expect('}');
            if ((seen & 8) == 0)
                throw Unexpected();
            var angle = new GridRotation((byte)rotation);
            if (island)
            {
                var transform = new LocalChunkTransform(new ChunkVector(x, y, checked((short)layer)), angle);
                Islands.Add(new IslandCandidateData(new IslandDefinitionId(islandName!), transform, data));
            }
            else
            {
                var transform = new LocalTileTransform(new TileVector(x, y, (short)layer), angle);
                Buildings.Add(new BuildingCandidateData(buildingId, transform, data, parent));
            }
        }

        private BuildingDefinitionId ReadBuildingId()
        {
            var name = ReadString();
            int hash = 17;
            foreach (char c in name)
                hash = unchecked(hash * 31 + c);
            if (_definitions.TryGetValue(hash, out var id) && name.SequenceEqual(id.Name.AsSpan()))
                return id;
            id = new BuildingDefinitionId(name.ToString());
            _definitions.TryAdd(hash, id);
            return id;
        }

        private byte[]? ReadBytes()
        {
            if (Peek() == 'n')
            {
                ReadNull();
                return null;
            }
            bool wrapped = Take('{');
            if (wrapped)
            {
                ExpectProperty(TypeProperty);
                RequireType(ByteArray);
                Expect(',');
                ExpectProperty("$value");
            }
            var value = ReadString();
            byte[] data = value.Length == 36 && Guid.TryParseExact(value, "D".AsSpan(), out var guid)
                ? guid.ToByteArray() : Convert.FromBase64String(value.ToString());
            if (wrapped)
                Expect('}');
            return data;
        }

        private void ReadNull()
        {
            if (Peek() != 'n')
                throw Unexpected();
            foreach (char character in "null")
            {
                if ((_position == _length && !Fill()) || _buffer[_position++] != character)
                    throw Unexpected();
            }
        }

        private void RequireType(WireType type)
        {
            if (!type.Matches(ReadString()))
                throw Unexpected();
        }

        private int ReadInt()
        {
            bool negative = Take('-');
            uint value = 0;
            int digits = 0;
            while (true)
            {
                if (_position == _length && !Fill())
                    break;
                uint digit = (uint)(_buffer[_position] - '0');
                if (digit > 9)
                    break;
                value = checked(value * 10 + digit);
                digits++;
                _position++;
                if (digits == 1 && digit == 0)
                    break;
            }
            if (digits == 0)
                throw Unexpected();
            return negative ? checked((int)-(long)value) : checked((int)value);
        }

        private ReadOnlySpan<char> ReadString()
        {
            Expect('"');
            while (true)
            {
                var remaining = _buffer.AsSpan(_position, _length - _position);
                int end = remaining.IndexOfAny('"', '\\');
                if (end >= 0)
                {
                    if (remaining[end] != '"')
                        throw Unexpected();
                    var value = remaining.Slice(0, end);
                    foreach (char c in value)
                        if (c < ' ')
                            throw Unexpected();
                    _position += end + 1;
                    return value;
                }
                if (!Fill())
                    throw Unexpected();
            }
        }

        private ReadOnlySpan<char> Property()
        {
            // Check the separator without refilling over a span that points into the buffer.
            var name = ReadString();
            if (_position < _length && _buffer[_position] == ':')
            {
                _position++;
                return name;
            }
            string spaced = name.ToString();
            Expect(':');
            return spaced.AsSpan();
        }

        private void ExpectProperty(string name)
        {
            if (!Property().SequenceEqual(name.AsSpan()))
                throw Unexpected();
        }

        private void Expect(char character)
        {
            if (!Take(character))
                throw Unexpected();
        }

        private bool Take(char character)
        {
            if (Peek() != character)
                return false;
            _position++;
            return true;
        }

        private int Peek()
        {
            while (_position < _length || Fill())
            {
                char c = _buffer[_position];
                if (c is not (' ' or '\t' or '\r' or '\n'))
                    return c;
                _position++;
            }
            return -1;
        }

        private bool Fill()
        {
            int remaining = _length - _position;
            if (_position != 0 && remaining != 0)
                Array.Copy(_buffer, _position, _buffer, 0, remaining);
            _consumed += _position;
            _position = 0;
            int read = _json.Read(_buffer, remaining, _buffer.Length - remaining);
            _length = remaining + read;
            return read != 0;
        }

        private JsonException Unexpected() => new JsonException($"Blueprint uses a different JSON layout at character {_consumed + _position}.");
    }
}
