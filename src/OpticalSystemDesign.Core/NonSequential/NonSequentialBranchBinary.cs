using System.Text;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Raytrace;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>STARRDB 6 chunks. Little-endian primitives, unrounded doubles, bounded UTF-8 group names.
/// The existing file header, summary, integrity digests and random-access index are unchanged.</summary>
internal static class NonSequentialBranchBinary
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private const int MaxGroupBytes = 4 * 128;
    private const int MaxChunkBranches = 512;

    [Flags]
    private enum Extra : byte
    {
        Object = 1, Interaction = 2, Field = 4, Scalar = 8, Local = 16, Entry = 32, Arrival = 64
    }

    public static ArraySegment<byte> Encode(IReadOnlyList<NonSequentialRayBranch> branches, int segments)
    {
        using var buffer = new MemoryStream(checked(segments * 176 + branches.Count * 96));
        using var writer = new BinaryWriter(buffer, Utf8, leaveOpen: true);
        Span<byte> guid = stackalloc byte[16];
        foreach (var branch in branches)
        {
            writer.Write(branch.Id);
            writer.Write(branch.Level);
            writer.Write((int)branch.TerminationReason);
            writer.Write(branch.FinalIntensity);
            writer.Write(branch.WavelengthNanometers);
            writer.Write((byte)((branch.ParentId.HasValue ? 1 : 0) | (branch.SourceObjectId.HasValue ? 2 : 0)
                | (branch.FinalOrigin.HasValue ? 4 : 0) | (branch.FinalDirection.HasValue ? 8 : 0)));
            if (branch.ParentId is long parent) writer.Write(parent);
            if (branch.SourceObjectId is Guid source) { source.TryWriteBytes(guid); writer.Write(guid); }
            if (branch.FinalOrigin is { } origin) Vector(writer, origin);
            if (branch.FinalDirection is { } direction) Vector(writer, direction);
            writer.Write(branch.Segments.Count);
            foreach (var s in branch.Segments)
            {
                var flags = (s.ObjectId.HasValue ? Extra.Object : 0) | (s.InteractionKind.HasValue ? Extra.Interaction : 0)
                    | (s.IncidentField is null ? 0 : Extra.Field) | (s.GeometricPhase is null ? 0 : Extra.Scalar)
                    | (s.DetectorHit is null ? 0 : Extra.Local) | (s.VolumeEntryPowerWatts.HasValue ? Extra.Entry : 0)
                    | (s.VolumeArrivalPowerWatts.HasValue ? Extra.Arrival : 0);
                writer.Write((byte)flags);
                writer.Write(s.BranchId);
                writer.Write(s.FaceNumber);
                if (s.ObjectId is Guid obj) { obj.TryWriteBytes(guid); writer.Write(guid); }
                if (s.InteractionKind is { } kind) writer.Write((int)kind);
                Vector(writer, s.Start); Vector(writer, s.End); Vector(writer, s.OutgoingDirection); Vector(writer, s.SurfaceNormal);
                writer.Write(s.WavelengthNanometers); writer.Write(s.Intensity); writer.Write(s.SegmentLength);
                writer.Write(s.CumulativePathLength); writer.Write(s.CumulativeOpticalPathLength);
                if (s.IncidentField is { } f)
                {
                    Vector(writer, f.State.First.Real); Vector(writer, f.State.First.Imaginary);
                    Vector(writer, f.State.Second.Real); Vector(writer, f.State.Second.Imaginary);
                    Group(writer, f.State.CoherenceGroup);
                    writer.Write(f.State.PhaseWavelengthNanometers.HasValue);
                    if (f.State.PhaseWavelengthNanometers is double wave) writer.Write(wave);
                    writer.Write(f.PowerWatts); writer.Write(f.RefractiveIndex);
                }
                if (s.GeometricPhase is { } scalar)
                {
                    writer.Write(scalar.PhaseRadians); writer.Write(scalar.WavelengthNanometers);
                    Group(writer, scalar.CoherenceGroup); writer.Write(scalar.RefractiveIndex);
                }
                if (s.DetectorHit is { } p) { writer.Write(p.X); writer.Write(p.Y); writer.Write(p.Z); }
                if (s.VolumeEntryPowerWatts is double entry) writer.Write(entry);
                if (s.VolumeArrivalPowerWatts is double arrival) writer.Write(arrival);
            }
        }
        return new(buffer.GetBuffer(), 0, checked((int)buffer.Length));
    }

    private static void Vector(BinaryWriter writer, Vector3D v)
    { writer.Write(v.X); writer.Write(v.Y); writer.Write(v.Z); }

    private static void Group(BinaryWriter writer, string value)
    {
        Span<byte> bytes = stackalloc byte[MaxGroupBytes];
        var size = Utf8.GetBytes(value, bytes);
        writer.Write((ushort)size);
        writer.Write(bytes[..size]);
    }

    public static IReadOnlyList<NonSequentialRayBranch> Decode(byte[] bytes, int count)
    {
        if (count is < 1 or > MaxChunkBranches) throw new InvalidDataException("无效的二进制分支数。");
        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = new BinaryReader(stream, Utf8);
        var result = new NonSequentialRayBranch[count];
        var remaining = NonSequentialDocument.MaximumSegmentsPerRay;
        try
        {
            for (var i = 0; i < count; i++)
            {
                var id = reader.ReadInt64();
                var level = reader.ReadInt32();
                var reason = (NonSequentialTerminationReason)reader.ReadInt32();
                var intensity = reader.ReadDouble();
                var wave = reader.ReadDouble();
                var flags = reader.ReadByte();
                if (flags > 15) throw new InvalidDataException("无效的光线分支标记。");
                long? parent = (flags & 1) != 0 ? reader.ReadInt64() : null;
                Guid? source = (flags & 2) != 0 ? Id(reader) : null;
                Vector3D? origin = (flags & 4) != 0 ? Vector(reader) : null;
                Vector3D? direction = (flags & 8) != 0 ? Vector(reader) : null;
                var length = reader.ReadInt32();
                if (length < 0 || length > remaining || length * 149L > stream.Length - stream.Position)
                    throw new InvalidDataException("无效的二进制分段数。");
                remaining -= length;
                var segments = new NonSequentialRaySegment[length];
                for (var j = 0; j < length; j++) segments[j] = Segment(reader);
                result[i] = new(id, parent, level, source, segments, reason, intensity, wave, origin, direction);
            }
            if (stream.Position != stream.Length) throw new InvalidDataException("光线分块包含多余数据。");
            return result;
        }
        catch (Exception e) when (e is EndOfStreamException or DecoderFallbackException)
        { throw new InvalidDataException("无效的二进制光线分块。", e); }
    }

    private static NonSequentialRaySegment Segment(BinaryReader reader)
    {
        var flags = (Extra)reader.ReadByte();
        if ((byte)flags > 127) throw new InvalidDataException("无效的光线分段标记。");
        var id = reader.ReadInt64();
        var face = reader.ReadInt32();
        Guid? obj = (flags & Extra.Object) != 0 ? Id(reader) : null;
        RayInteractionKind? interaction = (flags & Extra.Interaction) != 0 ? (RayInteractionKind)reader.ReadInt32() : null;
        var start = Vector(reader); var end = Vector(reader); var outgoing = Vector(reader); var normal = Vector(reader);
        var wave = reader.ReadDouble(); var intensity = reader.ReadDouble(); var length = reader.ReadDouble();
        var path = reader.ReadDouble(); var opticalPath = reader.ReadDouble();
        NonSequentialIncidentField? field = null;
        if ((flags & Extra.Field) != 0)
        {
            var a = new NonSequentialComplexVector(Vector(reader), Vector(reader));
            var b = new NonSequentialComplexVector(Vector(reader), Vector(reader));
            var group = Group(reader);
            double? phaseWave = reader.ReadByte() switch
            {
                0 => null,
                1 => reader.ReadDouble(),
                _ => throw new InvalidDataException("无效的相位波长标记。")
            };
            field = new(new(a, b, group) { PhaseWavelengthNanometers = phaseWave }, reader.ReadDouble(), reader.ReadDouble());
        }
        NonSequentialScalarPhase? scalar = (flags & Extra.Scalar) != 0
            ? new(reader.ReadDouble(), reader.ReadDouble(), Group(reader), reader.ReadDouble()) : null;
        DetectorLocalHit? local = (flags & Extra.Local) != 0
            ? new(Finite(reader), Finite(reader), Finite(reader)) : null;
        return new(id, obj, face, start, end, outgoing, normal, wave, intensity, length, path, opticalPath, interaction)
        {
            IncidentField = field,
            GeometricPhase = scalar,
            DetectorHit = local,
            VolumeEntryPowerWatts = (flags & Extra.Entry) != 0 ? Finite(reader) : null,
            VolumeArrivalPowerWatts = (flags & Extra.Arrival) != 0 ? Finite(reader) : null
        };
    }

    private static double Finite(BinaryReader reader)
    {
        var value = reader.ReadDouble();
        return double.IsFinite(value) ? value : throw new InvalidDataException("光线数据包含非有限值。");
    }
    private static Guid Id(BinaryReader reader)
    {
        Span<byte> bytes = stackalloc byte[16];
        reader.BaseStream.ReadExactly(bytes);
        return new Guid(bytes);
    }
    private static Vector3D Vector(BinaryReader reader) => new(reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble());
    private static string Group(BinaryReader reader)
    {
        int length = reader.ReadUInt16();
        if (length > MaxGroupBytes) throw new InvalidDataException("相干组名称过长。");
        Span<byte> bytes = stackalloc byte[length];
        reader.BaseStream.ReadExactly(bytes);
        return Utf8.GetString(bytes);
    }
}
