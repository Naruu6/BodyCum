using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using LZ4;
using UnityPlugin;
using Object = UnityPlugin.Object;

internal static class Sb3UtilityLoader
{
    internal static void Register(string path)
    {
        var root = Path.GetFullPath(path);
        var folders = new[] { root, Path.Combine(root, "plugins") };
        AppDomain.CurrentDomain.AssemblyResolve += (sender, request) =>
        {
            var name = new AssemblyName(request.Name).Name + ".dll";
            foreach (var folder in folders)
            {
                var file = Path.Combine(folder, name);
                if (File.Exists(file))
                    return Assembly.LoadFrom(file);
            }
            return null;
        };
    }
}

internal static class ShaderBundleWriter
{
    internal const long ShaderPathId = 2;
    private const int UnityFsSignatureSize = 26;
    private const int UnityFsHeaderSize = UnityFsSignatureSize + sizeof(ulong) + 3 * sizeof(uint);

    // The caller prepares any external references and the local fallback's path and cabinet.
    internal static void Write(UnityParser original, UnityParser standalone, Shader shader,
        string bundleName, string address, string output, Shader fallback = null)
    {
        var cabinet = standalone.Cabinet;
        shader.pathID = ShaderPathId;
        shader.file = cabinet;

        var preload = new List<PPtr<Object>> { new PPtr<Object>(shader) };
        if (fallback != null)
            preload.Insert(0, new PPtr<Object>(fallback));
        var bundle = new AssetBundle(cabinet)
        {
            pathID = 1,
            m_Name = bundleName,
            m_AssetBundleName = bundleName,
            m_RuntimeCompatibility = original.Cabinet.Bundle.m_RuntimeCompatibility,
            m_Dependencies = new List<string>(),
            m_PreloadTable = preload,
            m_MainAsset = new AssetInfo(cabinet) { asset = new PPtr<Object>((Component)null) },
            m_Container = new List<KeyValuePair<string, AssetInfo>>
            {
                new KeyValuePair<string, AssetInfo>(address, new AssetInfo(cabinet)
                {
                    asset = new PPtr<Object>(shader),
                    preloadIndex = 0,
                    preloadSize = preload.Count
                })
            }
        };
        cabinet.Components.Add(shader);
        if (fallback != null)
            cabinet.Components.Add(fallback);
        cabinet.Types.RemoveAll(type => type.typeId != (int)UnityClassID.Shader && type.typeId != (int)UnityClassID.AssetBundle);
        if (cabinet.Types.Count != 2 || cabinet.Components.Count != preload.Count + 1 || cabinet.Bundle != bundle)
            throw new InvalidDataException("Unexpected components in the standalone shader bundle.");

        using (var serialized = new MemoryStream())
        {
            cabinet.WriteTo(serialized);
            WriteUnityFs(output, original.ExtendedSignature, serialized.ToArray());
        }
    }

    private static void WriteUnityFs(string path, byte[] signature, byte[] serialized)
    {
        byte[] hash;
        using (var sha256 = SHA256.Create())
            hash = sha256.ComputeHash(serialized);
        var cabinetName = Encoding.ASCII.GetBytes("CAB-" + BitConverter.ToString(hash, 0, 16).Replace("-", "").ToLowerInvariant() + "\0");
        var data = LZ4Codec.EncodeHC(serialized, 0, serialized.Length);
        byte[] directory;
        using (var info = new MemoryStream())
        using (var writer = new BinaryWriter(info))
        {
            writer.Write(new byte[16]);
            WriteUInt32(writer, 1);
            WriteUInt32(writer, (uint)serialized.Length);
            WriteUInt32(writer, (uint)data.Length);
            writer.Write((byte)0);
            writer.Write((byte)3);
            WriteUInt32(writer, 1);
            WriteUInt64(writer, 0);
            WriteUInt64(writer, (ulong)serialized.Length);
            WriteUInt32(writer, 4);
            writer.Write(cabinetName);
            directory = info.ToArray();
        }
        var compressedDirectory = LZ4Codec.EncodeHC(directory, 0, directory.Length);
        using (var writer = new BinaryWriter(File.Create(path)))
        {
            writer.Write(signature, 0, UnityFsSignatureSize);
            WriteUInt64(writer, (ulong)(UnityFsHeaderSize + compressedDirectory.Length + data.Length));
            WriteUInt32(writer, (uint)compressedDirectory.Length);
            WriteUInt32(writer, (uint)directory.Length);
            WriteUInt32(writer, 0x43);
            writer.Write(compressedDirectory);
            writer.Write(data);
        }
    }

    private static void WriteUInt32(BinaryWriter writer, uint value)
    {
        writer.Write((byte)(value >> 24));
        writer.Write((byte)(value >> 16));
        writer.Write((byte)(value >> 8));
        writer.Write((byte)value);
    }

    private static void WriteUInt64(BinaryWriter writer, ulong value)
    {
        WriteUInt32(writer, (uint)(value >> 32));
        WriteUInt32(writer, (uint)value);
    }
}
