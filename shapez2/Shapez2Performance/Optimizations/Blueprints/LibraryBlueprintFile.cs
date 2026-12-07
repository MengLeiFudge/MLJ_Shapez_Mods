using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Globalization;
using System.IO;
using System.Text;
using Game.Core.Blueprint;
using Game.Core.Blueprint.Importer;
using Game.Core.Blueprint.Importer.Deserialization;
using Game.Core.Blueprints;

namespace Shapez2Performance;

internal sealed class LibraryBlueprintFile : IAnnotatedBlueprint, IBlueprint
{
    private const string Prefix = "SHAPEZ2-";
    private const int MaxMetadataBytes = 64 * 1024;
    private static readonly BlueprintIcon GenericIcon = BlueprintIcon.DefaultBuildingBlueprintIcon;

    private readonly IBlueprintImporter _importer;
    private readonly PerformanceLog _log;
    private readonly IBlueprintMetadata _metadata;
    private IAnnotatedBlueprint? _loaded;
    private bool _readHeader;

    internal BlueprintLibraryEntry Entry { get; }
    IBlueprint IAnnotatedBlueprint.Blueprint => this;
    IBlueprintMetadata IAnnotatedBlueprint.BlueprintMetadata => _metadata;

    internal LibraryBlueprintFile(string path, IBlueprintImporter importer, PerformanceLog log)
    {
        _importer = importer;
        _log = log;
        var metadata = new BlueprintMetadata();
        metadata.CustomData.Attach(GenericIcon);
        _metadata = metadata;
        Entry = new BlueprintLibraryEntry(Path.GetFileNameWithoutExtension(path), path, this, 5);
    }

    bool IEquatable<IBlueprint>.Equals(IBlueprint? other) =>
        ReferenceEquals(this, other) || (_loaded != null && _loaded.Blueprint.Equals(other));

    internal void ReadHeader(ref BlueprintIcon icon, ref int version)
    {
        if (_readHeader)
            return;
        _readHeader = true;
        try
        {
            using FileStream stream = File.OpenRead(Entry.SourcePath);
            Span<byte> head = stackalloc byte[32];
            string start = Encoding.UTF8.GetString(head.Slice(0, stream.Read(head))).TrimStart('\uFEFF', '\r', '\n', ' ', '\t');
            if (!start.StartsWith(Prefix, StringComparison.Ordinal))
                return;
            int separator = start.IndexOf('-', Prefix.Length);
            if (separator < 0 || !int.TryParse(start.AsSpan(Prefix.Length, separator - Prefix.Length),
                NumberStyles.None, CultureInfo.InvariantCulture, out int fileVersion))
                return;
            version = fileVersion;
            if (version != 5)
                return;

            // The metadata length in the format counts UTF-16 characters, not bytes.
            int bytes = (int)Math.Min(512, stream.Length);
            while (bytes > 0)
            {
                stream.Seek(-bytes, SeekOrigin.End);
                using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 512, leaveOpen: true);
                string tail = reader.ReadToEnd().TrimEnd();
                if (!tail.EndsWith("$", StringComparison.Ordinal))
                    return;
                int lengthStart = tail.LastIndexOf('_');
                if (lengthStart < 0 || !int.TryParse(tail.AsSpan(lengthStart + 1, tail.Length - lengthStart - 2),
                    NumberStyles.None, CultureInfo.InvariantCulture, out int length) || length == 0)
                    return;
                int metadataStart = lengthStart - length;
                if (metadataStart >= 0)
                {
                    if (_importer.Deserializer.TryDeserializeMetadata(tail.Substring(metadataStart, length), out var metadata, out _) &&
                        metadata.CustomData.TryGet<BlueprintIcon>(out var fileIcon))
                        icon = fileIcon;
                    return;
                }
                if (bytes == MaxMetadataBytes || bytes == stream.Length)
                    return;
                bytes = (int)Math.Min(Math.Min(bytes * 2, MaxMetadataBytes), stream.Length);
            }
        }
        catch (Exception e)
        {
            _log.LogDebug($"[blueprint library] 无法读取图标。{Entry.Title}。{e.Message}");
        }
    }

    internal const long BackgroundLoadBytes = 256 * 1024;

    internal bool ShouldPrepareInBackground()
    {
        try
        {
            return Entry.Blueprint is LibraryBlueprintFile && _importer.GetType() == typeof(BlueprintImporter) &&
                _importer.Deserializer.GetType() == typeof(BlueprintDeserializer) && new FileInfo(Entry.SourcePath).Length >= BackgroundLoadBytes;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal Task<BlueprintCandidate> Prepare(out string metadata, out int version)
    {
        string text = File.ReadAllText(Entry.SourcePath);
        if (!_importer.Disassembler.TryDisassembleBlueprint(text, out string content, out metadata, out version, out var error))
            throw error;
        IBlueprintDeserializer deserializer = _importer.Deserializer;
        return Task.Run(() => ReadCandidate(deserializer, content));
    }

    internal static BlueprintCandidate ReadCandidate(IBlueprintDeserializer deserializer, string content)
    {
        var candidate = new BlueprintCandidate(new List<IslandCandidateData>(), new List<BuildingCandidateData>(), 0);
        if (!deserializer.TryDeserialize(content, candidate, out var error))
            throw error;
        return candidate;
    }

    internal IAnnotatedBlueprint AcceptPrepared(BlueprintCandidate candidate, string metadata, int version)
    {
        if (Entry.Blueprint is not LibraryBlueprintFile)
            return Entry.Blueprint;
        var timer = Stopwatch.StartNew();
        if (!_importer.Migrator.TryMigrate(candidate, out var error) || !_importer.Sanitizer.TrySanitize(candidate, out error))
            throw error;
        double validationMilliseconds = timer.Elapsed.TotalMilliseconds;
        if (!_importer.Deserializer.TryDeserializeMetadata(metadata, out var annotation, out _))
            annotation = EmptyBlueprintMetadata.Instance;
        IAnnotatedBlueprint blueprint = PlatformBlueprintWriter.Write(_importer.Writer, candidate, annotation);
        Publish(blueprint, version);
        _log.LogInfo($"[blueprint library] 主线程生成蓝图用时 {timer.Elapsed.TotalMilliseconds:F2} 毫秒，其中迁移与校验 {validationMilliseconds:F2} 毫秒。{Entry.Title}");
        return blueprint;
    }

    internal IAnnotatedBlueprint? Load() => Load(out _);

    internal IAnnotatedBlueprint? Load(out Exception? failure)
    {
        failure = null;
        if (Entry.Blueprint is not LibraryBlueprintFile)
            return Entry.Blueprint;

        var timer = Stopwatch.StartNew();
        try
        {
            if (!_importer.TryImport(File.ReadAllText(Entry.SourcePath), out var blueprint, out int version, out var error))
                throw error;
            Publish(blueprint, version);
            _log.LogInfo($"[blueprint library] 导入 1 项，用时 {timer.Elapsed.TotalMilliseconds:F2} 毫秒。{Entry.Title}");
            return blueprint;
        }
        catch (Exception e)
        {
            failure = e;
            _log.LogWarning($"[blueprint library] 无法打开蓝图。{Entry.Title}。{e.GetBaseException().Message}");
            return null;
        }
    }

    private void Publish(IAnnotatedBlueprint blueprint, int version)
    {
        Entry.BlueprintIcon = blueprint.GetBlueprintIcon();
        Entry.AnnotatedVersionedBlueprint = new AnnotatedVersionedBlueprint(blueprint, version);
        _loaded = blueprint;
    }
}
