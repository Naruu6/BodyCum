using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

internal static class ShaderProgramTable
{
    private const int CountSize = sizeof(int);
    private const int EntrySize = 2 * sizeof(int);

    internal static int Count(byte[] blob)
    {
        if (blob.Length < CountSize + EntrySize)
            throw new InvalidDataException("Missing Unity shader program directory.");
        var count = BitConverter.ToInt32(blob, 0);
        if (count < 1 || count > (blob.Length - CountSize) / EntrySize)
            throw new InvalidDataException("Invalid Unity shader program count.");
        return count;
    }

    internal static ArraySegment<byte> Slice(byte[] blob, int index)
    {
        var count = Count(blob);
        if (index < 0 || index >= count)
            throw new InvalidDataException("Invalid Unity shader program index.");
        var entry = CountSize + index * EntrySize;
        var offset = BitConverter.ToInt32(blob, entry);
        var length = BitConverter.ToInt32(blob, entry + sizeof(int));
        if (length < 1 || offset < CountSize + count * EntrySize || offset > blob.Length - length)
            throw new InvalidDataException("Invalid Unity shader program bounds.");
        return new ArraySegment<byte>(blob, offset, length);
    }

    internal static byte[] Read(byte[] blob, int index)
    {
        var segment = Slice(blob, index);
        var result = new byte[segment.Count];
        Buffer.BlockCopy(blob, segment.Offset, result, 0, segment.Count);
        return result;
    }

    internal static byte[] Write(IList<byte[]> programs)
    {
        using (var stream = new MemoryStream())
        using (var writer = new BinaryWriter(stream))
        {
            var offset = CountSize + programs.Count * EntrySize;
            writer.Write(programs.Count);
            foreach (var program in programs)
            {
                writer.Write(offset);
                writer.Write(program.Length);
                offset += program.Length;
            }
            foreach (var program in programs)
                writer.Write(program);
            return stream.ToArray();
        }
    }
}

// Unity 5.6 stores the shader statistics, aligned keywords, bytecode and bindings in that order.
internal sealed class PackedD3D11Program
{
    internal const int VertexSm40 = 15;
    internal const int PixelSm40 = 17;
    internal const int PixelSm50 = 18;
    private const int ProgramTypeOffset = sizeof(int);
    private const int StatisticsSize = 6 * sizeof(int);
    private const int D3D11BindingHeaderSize = 6;
    private const int DxbcSizeOffset = 24;
    private const int DxbcHeaderSize = 32;
    private readonly byte[] _program;
    private readonly int _keywordEnd;
    private readonly string[] _keywords;
    internal readonly int Type;
    internal readonly int BindingsOffset;

    internal PackedD3D11Program(byte[] program)
    {
        _program = program;
        using (var stream = new MemoryStream(program, false))
        using (var reader = new BinaryReader(stream))
        {
            if (stream.Length < StatisticsSize + 2 * sizeof(int) + D3D11BindingHeaderSize + DxbcHeaderSize)
                throw new InvalidDataException("Truncated Unity Direct3D 11 program.");
            stream.Position = ProgramTypeOffset;
            Type = reader.ReadInt32();
            stream.Position = StatisticsSize;
            var count = reader.ReadInt32();
            if (count < 0 || count > (stream.Length - stream.Position) / sizeof(int))
                throw new InvalidDataException("Invalid Unity shader keyword count.");
            _keywords = new string[count];
            for (var i = 0; i < count; i++)
                _keywords[i] = ReadName(reader);
            _keywordEnd = (int)stream.Position;

            var codeLength = reader.ReadInt32() - D3D11BindingHeaderSize;
            var codeOffset = (int)stream.Position + D3D11BindingHeaderSize;
            if (codeLength < DxbcHeaderSize || codeOffset > program.Length - codeLength ||
                Encoding.ASCII.GetString(program, codeOffset, 4) != "DXBC" ||
                BitConverter.ToInt32(program, codeOffset + DxbcSizeOffset) != codeLength)
                throw new InvalidDataException("Invalid Unity Direct3D 11 bytecode block.");
            BindingsOffset = (int)Align(codeOffset + codeLength);
            if (BindingsOffset > program.Length)
                throw new InvalidDataException("Truncated Unity shader bindings.");
        }
    }

    internal bool HasKeyword(string name) { return Array.IndexOf(_keywords, name) >= 0; }

    internal void WriteBytecode(BinaryWriter writer, byte[] code, byte textures, byte buffers, bool keepKeywords)
    {
        writer.Write(_program, 0, keepKeywords ? _keywordEnd : StatisticsSize);
        if (!keepKeywords)
            writer.Write(0);
        writer.Write(code.Length + D3D11BindingHeaderSize);
        writer.Write((byte)1);
        writer.Write(textures);
        writer.Write(buffers);
        writer.Write(textures); // One sampler per texture.
        writer.Write((byte)0);
        writer.Write((byte)0);
        writer.Write(code);
        while ((writer.BaseStream.Position & 3) != 0)
            writer.Write((byte)0);
    }

    internal static string ReadName(BinaryReader reader)
    {
        var stream = reader.BaseStream;
        var length = reader.ReadInt32();
        if (length < 0 || length > 16384 || Align(stream.Position + length) > stream.Length)
            throw new InvalidDataException("Invalid Unity shader name length or padding.");
        var bytes = reader.ReadBytes(length);
        stream.Position = Align(stream.Position);
        return Encoding.ASCII.GetString(bytes);
    }

    private static long Align(long position) { return (position + 3) & ~3L; }
}
