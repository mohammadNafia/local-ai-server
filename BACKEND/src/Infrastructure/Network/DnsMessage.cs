using System.Buffers.Binary;
using System.Net;
using System.Text;

namespace LocalAiServer.Infrastructure.Network;

public static class DnsType
{
    public const ushort A = 1;
    public const ushort Ptr = 12;
    public const ushort Txt = 16;
    public const ushort Aaaa = 28;
    public const ushort Srv = 33;
    public const ushort Any = 255;
}

public sealed record DnsQuestion(string Name, ushort Type, bool UnicastResponse);

/// <summary>A resource record. <see cref="Data"/> holds the decoded value: IPAddress (A), string (PTR target), SrvData, or string[] (TXT).</summary>
public sealed record DnsRecord(string Name, ushort Type, uint Ttl, object Data, bool CacheFlush = false);

public sealed record SrvData(ushort Priority, ushort Weight, ushort Port, string Target);

/// <summary>
/// The small subset of the DNS wire format (RFC 1035) that mDNS / DNS-SD needs: questions and A, PTR, SRV, TXT records. Names are written
/// uncompressed (always valid) and read with compression pointers (other responders use them).
/// </summary>
public sealed class DnsMessage
{
    public ushort Id { get; set; }
    public bool IsResponse { get; set; }
    public bool Authoritative { get; set; }
    public List<DnsQuestion> Questions { get; } = new();
    public List<DnsRecord> Answers { get; } = new();
    public List<DnsRecord> Additionals { get; } = new();

    public byte[] Encode()
    {
        var b = new List<byte>(512);
        void U16(ushort v) { b.Add((byte)(v >> 8)); b.Add((byte)v); }
        void U32(uint v) { U16((ushort)(v >> 16)); U16((ushort)v); }
        void Name(string name)
        {
            foreach (var label in name.TrimEnd('.').Split('.', StringSplitOptions.RemoveEmptyEntries))
            {
                var bytes = Encoding.UTF8.GetBytes(label);
                if (bytes.Length > 63) bytes = bytes[..63];
                b.Add((byte)bytes.Length);
                b.AddRange(bytes);
            }
            b.Add(0);
        }
        void Record(DnsRecord r)
        {
            Name(r.Name);
            U16(r.Type);
            U16((ushort)(1 | (r.CacheFlush ? 0x8000 : 0)));
            U32(r.Ttl);
            var lenAt = b.Count;
            U16(0);
            var start = b.Count;
            switch (r.Data)
            {
                case IPAddress ip: b.AddRange(ip.GetAddressBytes()); break;
                case SrvData srv: U16(srv.Priority); U16(srv.Weight); U16(srv.Port); Name(srv.Target); break;
                case string[] txt:
                    if (txt.Length == 0) b.Add(0);
                    foreach (var s in txt)
                    {
                        var bytes = Encoding.UTF8.GetBytes(s);
                        if (bytes.Length > 255) bytes = bytes[..255];
                        b.Add((byte)bytes.Length);
                        b.AddRange(bytes);
                    }
                    break;
                case string target: Name(target); break;
            }
            var len = b.Count - start;
            b[lenAt] = (byte)(len >> 8);
            b[lenAt + 1] = (byte)len;
        }

        U16(Id);
        U16((ushort)((IsResponse ? 0x8000 : 0) | (Authoritative ? 0x0400 : 0)));
        U16((ushort)Questions.Count);
        U16((ushort)Answers.Count);
        U16(0);
        U16((ushort)Additionals.Count);
        foreach (var q in Questions)
        {
            Name(q.Name);
            U16(q.Type);
            U16((ushort)(1 | (q.UnicastResponse ? 0x8000 : 0)));
        }
        foreach (var r in Answers) Record(r);
        foreach (var r in Additionals) Record(r);
        return b.ToArray();
    }

    /// <summary>Parses a packet; returns null for anything malformed (mDNS traffic from other devices is untrusted input).</summary>
    public static DnsMessage? TryDecode(ReadOnlySpan<byte> data)
    {
        try { return Decode(data.ToArray()); }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentOutOfRangeException or ArgumentException or FormatException or InvalidDataException)
        {
            return null;
        }
    }

    private static DnsMessage Decode(byte[] d)
    {
        if (d.Length < 12) throw new InvalidDataException();
        var m = new DnsMessage { Id = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(0)) };
        var flags = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(2));
        m.IsResponse = (flags & 0x8000) != 0;
        m.Authoritative = (flags & 0x0400) != 0;
        int qd = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(4)), an = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(6)),
            ns = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(8)), ar = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(10));
        if (qd + an + ns + ar > 200) throw new InvalidDataException();
        var pos = 12;
        for (var i = 0; i < qd; i++)
        {
            var name = ReadName(d, ref pos);
            var type = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(pos));
            var cls = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(pos + 2));
            pos += 4;
            m.Questions.Add(new DnsQuestion(name, type, (cls & 0x8000) != 0));
        }
        for (var i = 0; i < an + ns + ar; i++)
        {
            var r = ReadRecord(d, ref pos);
            if (r is null) continue;
            if (i < an) m.Answers.Add(r);
            else if (i >= an + ns) m.Additionals.Add(r);
        }
        return m;
    }

    private static DnsRecord? ReadRecord(byte[] d, ref int pos)
    {
        var name = ReadName(d, ref pos);
        var type = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(pos));
        var cls = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(pos + 2));
        var ttl = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(pos + 4));
        var len = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(pos + 8));
        pos += 10;
        var start = pos;
        if (start + len > d.Length) throw new InvalidDataException();
        pos += len;
        var flush = (cls & 0x8000) != 0;
        var p = start;
        switch (type)
        {
            case DnsType.A when len == 4: return new DnsRecord(name, type, ttl, new IPAddress(d.AsSpan(start, 4)), flush);
            case DnsType.Ptr: return new DnsRecord(name, type, ttl, ReadName(d, ref p), flush);
            case DnsType.Srv:
                var srv = new SrvData(BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(start)), BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(start + 2)),
                    BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(start + 4)), "");
                p = start + 6;
                return new DnsRecord(name, type, ttl, srv with { Target = ReadName(d, ref p) }, flush);
            case DnsType.Txt:
                var list = new List<string>();
                while (p < start + len)
                {
                    var l = d[p++];
                    if (p + l > start + len) throw new InvalidDataException();
                    if (l > 0) list.Add(Encoding.UTF8.GetString(d, p, l));
                    p += l;
                }
                return new DnsRecord(name, type, ttl, list.ToArray(), flush);
            default: return null;
        }
    }

    private static string ReadName(byte[] d, ref int pos)
    {
        var labels = new List<string>();
        var jumped = false;
        var p = pos;
        for (var guard = 0; guard < 128; guard++)
        {
            var len = d[p];
            if (len == 0)
            {
                p++;
                if (!jumped) pos = p;
                return string.Join('.', labels);
            }
            if ((len & 0xC0) == 0xC0)
            {
                var target = ((len & 0x3F) << 8) | d[p + 1];
                if (!jumped) pos = p + 2;
                jumped = true;
                if (target >= d.Length) throw new InvalidDataException();
                p = target;
                continue;
            }
            if (len > 63) throw new InvalidDataException();
            labels.Add(Encoding.UTF8.GetString(d, p + 1, len));
            p += 1 + len;
        }
        throw new InvalidDataException("name too long or pointer loop");
    }
}
