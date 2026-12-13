using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using LZ4;
using UnityPlugin;

// Author a two-program Unity 5.6 shader from HLSL and the local shader's serialization template.
internal static class PackHairShader
{
    private const long TemplatePathId = -6692073393702066725L;
    private static readonly string[] HairTextures = { "_HairSourceTex", "_HairAlphaTex", "_HairPatternTex" };
    private static readonly string[] HairVectors =
    {
        "_HairProjectionX", "_HairProjectionY", "_HairProjectionZ", "_HairJuiceColor",
        "_HairJuiceParams", "_HairSourceTex_ST", "_HairAlphaTex_ST", "_HairAlphaParams", "_HairPatternTex_ST"
    };
    internal static readonly string[] SkinVectors = HairVectors.Concat(new[] { "_SkinMask_ST", "_InnerBustGain" }).ToArray();
    // The eye coverage target is set by the camera command buffer.
    internal const string EyeMaskGlobal = "_BodyCumEyeMask";
    internal static readonly string[] SkinTextures = HairTextures.Concat(new[] { "_SkinMask", EyeMaskGlobal }).ToArray();

    public static int Main(string[] args)
    {
        bool kksSkin = args.Length == 5 && args[4] == "--kks-skin";
        bool skin = kksSkin || (args.Length == 5 && args[4] == "--skin");
        bool bake = args.Length == 5 && args[4] == "--bust-bake";
        if (args.Length != 4 && !skin && !bake)
        {
            Console.Error.WriteLine("Usage: PackHairShader.exe <SB3Utility folder> <mm_base.unity3d> <source HLSL> <output bundle> [--skin|--bust-bake]");
            return 2;
        }
        Sb3UtilityLoader.Register(args[0]);
        try
        {
            BuildBundle(args[1], args[2], args[3], skin, bake, kksSkin);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void BuildBundle(string input, string hlslPath, string output, bool skin, bool bake, bool kksSkin)
    {
        var shaderName = skin ? "SkinEffects/BodyCum Skin Projection" : "SkinEffects/Hair Juice Projection";
        var address = skin ? "assets/skineffects/bodycum_skin.shader" : "assets/skineffects/hair_juice.shader";
        var bundleName = skin ? "skineffects_bodycum_skin" : "skineffects_hair_juice";
        // Skin retains its original C9 mask ST. Hair alone adds C9 dimensions and C10 local offsets.
        var vectors = skin ? SkinVectors :
            HairVectors.Concat(new[] { "_HairProjectionDimensions", "_HairProjectionOffsets" }).ToArray();
        var textures = skin ? SkinTextures : HairTextures.Concat(new[] { "_HairDirectionMask" }).ToArray();
        if (kksSkin)
        {
            shaderName = "SkinEffects/BodyCum KKS Skin Projection";
            address = "assets/skineffects/bodycum_kks_skin.shader";
            bundleName = "skineffects_bodycum_kks_skin";
        }
        var sourceCode = ReadProjectionSource(hlslPath, skin, bake);
        if (bake)
        {
            shaderName = "Hidden/BodyCum/BustPatternBake";
            address = "assets/bodycum/bust_pattern_bake.shader";
            bundleName = "bodycum_bust_pattern_bake";
            vectors = new[] { "_BustBakeScale", "_BustBakeTransform", "_BustBakeLayout" };
            textures = new[] { "_BustBakeSource", "_BustBakeArms", "_BustBakeArmSource" };
        }
        var vertexCode = Dxbc.Compile("#define HAIR_VERTEX\n" + sourceCode, "vs_4_0");
        var pixelCode = Dxbc.Compile(sourceCode, "ps_4_0");
        using (var original = new UnityParser(input))
        using (var standalone = new UnityParser(original))
        {
            var source = original.Cabinet;
            var cabinet = standalone.Cabinet;
            if (source.Version != "5.6.2f1")
                throw new InvalidDataException("Expected the local Unity 5.6.2f1 shader bundle.");
            Shader shader = source.LoadComponent(TemplatePathId);
            if (shader == null || shader.m_ParsedForm.m_Name != "Shader Forge/main_skin" ||
                shader.platforms.Count != 1 || shader.platforms[0] != 4)
                throw new InvalidDataException("Could not find the Direct3D 11 serialization template.");

            var raw = LZ4Codec.Decode(shader.compressedBlob, (int)shader.offsets[0], (int)shader.compressedLengths[0], (int)shader.decompressedLengths[0]);
            var pass = shader.m_ParsedForm.m_SubShaders.SelectMany(s => s.m_Passes)
                .Single(p => p.progVertex.m_SubPrograms.Any(s => s.m_BlobIndex == 4));
            var vertex = pass.progVertex.m_SubPrograms.Single(s => s.m_BlobIndex == 4);
            var pixel = pass.progFragment.m_SubPrograms.Single(s => s.m_BlobIndex == 8);
            if (!skin && !bake)
                ValidateSurfaceChannels(vertex, vertexCode);
            var vectorType = pixel.m_Parameters.m_ConstantBuffers.First().m_VectorParams.First().m_Type;
            var blob = WritePrograms(ShaderProgramTable.Read(raw, 4), ShaderProgramTable.Read(raw, 12), vertexCode, pixelCode, vectors, textures);

            var names = pass.m_NameIndices.ToDictionary(pair => pair.Key, pair => pair.Value);
            var nextIndex = names.Values.Max() + 1;
            foreach (var name in vectors.Concat(textures))
                names.Add(name, nextIndex++);
            pass.m_NameIndices = names.OrderBy(pair => pair.Key, StringComparer.Ordinal).ToList();

            vertex.m_BlobIndex = 0;
            vertex.m_GlobalKeywordIndices.Clear();
            pixel.m_BlobIndex = 1;
            pixel.m_GlobalKeywordIndices.Clear();
            pass.progVertex.m_SubPrograms.Clear();
            pass.progVertex.m_SubPrograms.Add(vertex);
            pass.progFragment.m_SubPrograms.Clear();
            pass.progFragment.m_SubPrograms.Add(pixel);
            SetupPixelBindings(pixel.m_Parameters, names, vectorType, cabinet.VersionNumber, vectors, textures);
            ValidatePixelSamplerBindings(ShaderProgramTable.Read(blob, 1), pixel.m_Parameters, names, textures);

            SetOverlayState(pass, skin || bake);
            if (kksSkin)
                pass.m_State.zTest.val = 3; // Equal against the KKS skin pass, including its native cutouts.
            if (bake)
            {
                var state = pass.m_State;
                state.culling.val = 0;
                state.zTest.val = 8;
                state.rtBlend0.srcBlend.val = state.rtBlend0.srcBlendAlpha.val = 1;
                state.rtBlend0.destBlend.val = state.rtBlend0.destBlendAlpha.val = 0;
                state.rtBlend0.colMask.val = 15;
            }
            var subShader = shader.m_ParsedForm.m_SubShaders.Single(s => s.m_Passes.Contains(pass));
            subShader.m_Passes.Clear();
            subShader.m_Passes.Add(pass);
            var parsed = shader.m_ParsedForm;
            parsed.m_SubShaders.Clear();
            parsed.m_SubShaders.Add(subShader);
            SetShaderProperties(parsed, vectors, textures);
            parsed.m_Name = shaderName;
            parsed.m_CustomEditorName = string.Empty;
            parsed.m_FallbackName = string.Empty;
            parsed.m_Dependencies.Clear();
            shader.m_Dependencies.Clear();
            cabinet.References.Clear();
            shader.compressedBlob = LZ4Codec.EncodeHC(blob, 0, blob.Length);
            shader.offsets[0] = 0;
            shader.compressedLengths[0] = (uint)shader.compressedBlob.Length;
            shader.decompressedLengths[0] = (uint)blob.Length;

            ShaderBundleWriter.Write(original, standalone, shader, bundleName, address, output);
        }

        using (var check = new UnityParser(output))
        {
            Shader packed = check.Cabinet.LoadComponent(ShaderBundleWriter.ShaderPathId);
            var pass = packed.m_ParsedForm.m_SubShaders.Single().m_Passes.Single();
            if (check.Cabinet.Bundle.m_Container.Single().Key != address ||
                !vectors.Concat(textures.Where(name => name != EyeMaskGlobal)).SequenceEqual(packed.m_ParsedForm.m_PropInfo.m_Props.Select(p => p.m_Name)) ||
                packed.m_ParsedForm.m_Name != shaderName || pass.progVertex.m_SubPrograms.Single().m_BlobIndex != 0 ||
                pass.progFragment.m_SubPrograms.Single().m_BlobIndex != 1)
                throw new InvalidDataException("Projection shader bundle did not round-trip.");
            if (!skin && !bake)
                ValidateSurfaceChannels(pass.progVertex.m_SubPrograms.Single(), vertexCode);
            var readback = LZ4Codec.Decode(packed.compressedBlob, (int)packed.offsets[0],
                (int)packed.compressedLengths[0], (int)packed.decompressedLengths[0]);
            var names = pass.m_NameIndices.ToDictionary(pair => pair.Key, pair => pair.Value);
            ValidatePixelSamplerBindings(ShaderProgramTable.Read(readback, 1),
                pass.progFragment.m_SubPrograms.Single().m_Parameters, names, textures);
        }
        Console.WriteLine("Verified " + Path.GetFullPath(output));
    }

    internal static string ReadProjectionSource(string hlslPath, bool skin, bool bake)
    {
        var source = File.ReadAllText(hlslPath);
        var folder = Path.GetDirectoryName(hlslPath);
        if (skin || bake)
            source = source.Replace("#include \"BustPatternWarp.hlsl\"", File.ReadAllText(Path.Combine(folder, "BustPatternWarp.hlsl")));
        if (skin)
            source = source.Replace("#include \"SkinJuiceCoverage.hlsl\"", File.ReadAllText(Path.Combine(folder, "SkinJuiceCoverage.hlsl")));
        return source;
    }

    private static void ValidateSurfaceChannels(SerializedSubProgram vertex, byte[] code)
    {
        // Unity mesh channel 4 is UV1, bound to shader channel 5 (TEXCOORD1).
        // Keep the native binding tail, but reject templates that would silently
        // feed zeros to the frozen three-dimensional surface coordinates.
        if ((vertex.m_Channels.m_SourceMap & (1 << 4)) == 0 ||
            !vertex.m_Channels.m_Channels.Any(channel => channel.source == 4 && channel.target == 5))
            throw new InvalidDataException("The projection vertex program does not bind mesh UV1.");

        var signature = Dxbc.FindChunk(code, "ISGN");
        if (signature < 0)
            throw new InvalidDataException("The projection vertex input signature is missing.");
        var count = BitConverter.ToInt32(code, signature + 8);
        for (var index = 0; index < count; index++)
        {
            var entry = signature + 16 + index * 24;
            var name = signature + 8 + BitConverter.ToInt32(code, entry);
            var end = Array.IndexOf(code, (byte)0, name);
            if (end < 0)
                throw new InvalidDataException("The projection vertex input signature is invalid.");
            if (Encoding.ASCII.GetString(code, name, end - name) == "TEXCOORD" &&
                BitConverter.ToInt32(code, entry + 4) == 1 &&
                (code[entry + 20] & 15) == 15 && (code[entry + 21] & 15) == 15)
                return;
        }
        throw new InvalidDataException("The projection vertex shader must read TEXCOORD1.xyzw.");
    }

    private static void SetShaderProperties(SerializedShader shader, string[] vectors, string[] textures)
    {
        var oldProperties = shader.m_PropInfo.m_Props;
        var vector = oldProperties.Single(p => p.m_Name == "_LiquidTiling");
        var texture = oldProperties.Single(p => p.m_Name == "_MainTex");
        var properties = new List<SerializedProperty>();
        foreach (var parameter in vectors)
        {
            float[] defaults = new float[4];
            if (parameter == "_HairJuiceColor")
                defaults = new[] { 1f, 1f, 1f, 0f };
            else if (parameter.EndsWith("_ST", StringComparison.Ordinal))
                defaults = new[] { 1f, 1f, 0f, 0f };
            properties.Add(BuildProperty(vector, parameter, defaults));
        }
        for (int slot = 0; slot < textures.Length; slot++)
        {
            if (textures[slot] == EyeMaskGlobal) continue;
            var property = BuildProperty(texture, textures[slot], new float[4]);
            // Projection patterns and region masks contribute no coverage until supplied at runtime.
            if (slot >= 2)
                property.m_DefTexture.m_DefaultName = "black";
            properties.Add(property);
        }
        shader.m_PropInfo.m_Props = properties;
    }

    internal static SerializedProperty BuildProperty(SerializedProperty template, string name, float[] values)
    {
        return new SerializedProperty
        {
            m_Name = name,
            m_Description = name,
            m_Attributes = new List<string>(),
            m_Type = template.m_Type,
            m_Flags = template.m_Flags,
            m_DefTexture = template.m_DefTexture.Clone(),
            m_DefValue = new List<float>(values)
        };
    }

    internal static void SetupPixelBindings(SerializedProgramParameters parameters, Dictionary<string, int> names,
        sbyte vectorType, uint version, string[] vectors, string[] textures)
    {
        parameters.m_VectorParams.Clear();
        parameters.m_MatrixParams.Clear();
        parameters.m_TextureParams.Clear();
        parameters.m_BufferParams.Clear();
        parameters.m_UAVParams.Clear();
        var globals = parameters.m_ConstantBuffers.Single(b => b.m_NameIndex == names["$Globals"]);
        globals.m_VectorParams.Clear();
        globals.m_MatrixParams.Clear();
        globals.m_Size = 16 * vectors.Length;
        for (int i = 0; i < vectors.Length; i++)
        {
            using (var stream = new MemoryStream(new byte[16]))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(names[vectors[i]]);
                writer.Write(16 * i);
                writer.Write(0);
                writer.Write(vectorType);
                writer.Write((sbyte)4);
                stream.Position = 0;
                globals.m_VectorParams.Add(new VectorParameter(stream));
            }
        }
        parameters.m_ConstantBuffers.Clear();
        parameters.m_ConstantBuffers.Add(globals);
        var binding = parameters.m_ConstantBufferBindings.Single(b => b.m_NameIndex == globals.m_NameIndex);
        binding.m_Index = 0;
        parameters.m_ConstantBufferBindings.Clear();
        parameters.m_ConstantBufferBindings.Add(binding);
        for (int slot = 0; slot < textures.Length; slot++)
            parameters.m_TextureParams.Add(TextureBinding(names[textures[slot]], slot, version));
    }

    private static TextureParameter TextureBinding(int nameIndex, int slot, uint version)
    {
        using (var stream = new MemoryStream(new byte[16]))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(nameIndex);
            writer.Write(slot);
            writer.Write(slot);
            writer.Write((sbyte)2);
            stream.Position = 0;
            return new TextureParameter(stream, version);
        }
    }

    internal static void SetOverlayState(SerializedPass pass, bool skin)
    {
        // Preserve the template's literal-value markers and its double-sided LessEqual test.
        var state = pass.m_State;
        state.zWrite.val = 0;
        if (!skin)
        {
            // The CPU-skinned overlay must pass the source surface's depth despite CPU/GPU rounding.
            // A small decal bias avoids coplanar depth competition without disabling occlusion.
            state.offsetFactor.val = -1;
            state.offsetUnits.val = -1;
        }
        state.rtBlend0.srcBlend.val = 5; // SrcAlpha.
        state.rtBlend0.destBlend.val = 10; // OneMinusSrcAlpha.
        state.rtBlend0.srcBlendAlpha.val = 0;
        state.rtBlend0.destBlendAlpha.val = 1;
        state.rtBlend0.colMask.val = 14; // Preserve destination alpha.
    }

    private static byte[] WritePrograms(byte[] vertexTemplate, byte[] pixelTemplate, byte[] vertexCode, byte[] pixelCode,
        string[] vectors, string[] textures)
    {
        var vertexProgram = new PackedD3D11Program(vertexTemplate);
        var pixelProgram = new PackedD3D11Program(pixelTemplate);
        if (vertexProgram.Type != PackedD3D11Program.VertexSm40 || pixelProgram.Type != PackedD3D11Program.PixelSm40)
            throw new InvalidDataException("Unexpected Direct3D 11 serialization template program type.");
        using (var vertex = new MemoryStream())
        using (var pixel = new MemoryStream())
        using (var vertexWriter = new BinaryWriter(vertex))
        using (var pixelWriter = new BinaryWriter(pixel))
        {
            vertexProgram.WriteBytecode(vertexWriter, vertexCode, 0, 2, keepKeywords: false);
            var bindings = vertexProgram.BindingsOffset;
            vertexWriter.Write(vertexTemplate, bindings, vertexTemplate.Length - bindings);

            pixelProgram.WriteBytecode(pixelWriter, pixelCode, (byte)textures.Length, 1, keepKeywords: false);
            WritePixelBindings(pixelWriter, vectors, textures);
            return ShaderProgramTable.Write(new[] { vertex.ToArray(), pixel.ToArray() });
        }
    }

    internal static void WritePixelBindings(BinaryWriter writer, string[] vectors, string[] textures)
    {
        writer.Write(0); // Mesh channel mask.
        writer.Write(0); // Mesh channel bindings.
        writer.Write(2); // Empty root parameter group and $Globals.
        WriteBufferHeader(writer, string.Empty, 0, 0);
        WriteBufferHeader(writer, "$Globals", 16 * vectors.Length, vectors.Length);
        for (int i = 0; i < vectors.Length; i++)
        {
            WriteName(writer, vectors[i]);
            writer.Write(0); // Float.
            writer.Write(1); // Rows.
            writer.Write(4); // Components.
            writer.Write(0); // No array.
            writer.Write(0); // No matrix transpose.
            writer.Write(16 * i);
        }
        writer.Write(textures.Length + 1);
        for (int slot = 0; slot < textures.Length; slot++)
            WriteBinding(writer, textures[slot], 0, slot, 2, slot);
        WriteBinding(writer, "$Globals", 1, 0, 0, 0);
    }

    internal static void ValidatePixelSamplerBindings(byte[] program, SerializedProgramParameters parameters,
        Dictionary<string, int> names, string[] textures)
    {
        var header = new PackedD3D11Program(program);
        using (var stream = new MemoryStream(program, false))
        using (var reader = new BinaryReader(stream))
        {
            stream.Position = header.BindingsOffset;
            if (reader.ReadInt32() != 0 || reader.ReadInt32() != 0)
                throw new InvalidDataException("Unexpected pixel mesh-channel bindings.");
            int groups = reader.ReadInt32();
            if (groups < 0 || groups > 16) throw new InvalidDataException("Invalid pixel buffer count.");
            for (int group = 0; group < groups; group++)
            {
                PackedD3D11Program.ReadName(reader); reader.ReadInt32(); int count = reader.ReadInt32();
                if (count < 0 || count > 256) throw new InvalidDataException("Invalid pixel parameter count.");
                for (int entry = 0; entry < count; entry++)
                {
                    PackedD3D11Program.ReadName(reader);
                    for (int field = 0; field < 6; field++) reader.ReadInt32();
                }
            }
            if (reader.ReadInt32() != textures.Length + 1 || parameters.m_TextureParams.Count != textures.Length)
                throw new InvalidDataException("Raw and serialized pixel resource counts differ.");
            var found = new HashSet<string>(StringComparer.Ordinal);
            for (int entry = 0; entry < textures.Length + 1; entry++)
            {
                string name = PackedD3D11Program.ReadName(reader);
                int kind = reader.ReadInt32(), slot = reader.ReadInt32(), encoded = reader.ReadInt32();
                if (!found.Add(name)) throw new InvalidDataException("Duplicate pixel resource binding.");
                if (name == "$Globals")
                {
                    if (kind != 1 || slot != 0 || encoded != 0)
                        throw new InvalidDataException("Invalid raw pixel constant-buffer binding.");
                    continue;
                }
                int expected = Array.IndexOf(textures, name);
                if (expected < 0 || kind != 0 || slot != expected || encoded != (2 | (expected << 8)))
                    throw new InvalidDataException("Invalid raw texture/sampler pair for " + name + ".");
                var serialized = parameters.m_TextureParams.Single(p => p.m_NameIndex == names[name]);
                if (serialized.m_Index != slot || serialized.m_SamplerIndex != (encoded >> 8) ||
                    serialized.m_Dim != (encoded & 255) || serialized.m_MultiSampled)
                    throw new InvalidDataException("Raw and serialized texture/sampler pairs differ for " + name + ".");
            }
            if (stream.Position != stream.Length)
                throw new InvalidDataException("Unexpected trailing raw pixel binding data.");
        }
    }

    private static void WriteBufferHeader(BinaryWriter writer, string name, int length, int parameters)
    {
        WriteName(writer, name);
        writer.Write(length);
        writer.Write(parameters);
    }

    private static void WriteBinding(BinaryWriter writer, string name, int kind, int slot, int dimension, int samplerIndex)
    {
        if (dimension < 0 || dimension > 255 || samplerIndex < 0 || samplerIndex > 15)
            throw new InvalidDataException("Invalid Direct3D texture/sampler binding.");
        WriteName(writer, name);
        writer.Write(kind);
        writer.Write(slot);
        // Unity 5.6's raw D3D resource word contains BOTH the texture dimension
        // and the sampler index. Omitting the upper byte assigns every texture s0.
        writer.Write(dimension | (samplerIndex << 8));
    }

    private static void WriteName(BinaryWriter writer, string name)
    {
        var bytes = Encoding.ASCII.GetBytes(name);
        writer.Write(bytes.Length);
        writer.Write(bytes);
        Align(writer);
    }

    private static void Align(BinaryWriter writer)
    {
        while ((writer.BaseStream.Position & 3) != 0)
            writer.Write((byte)0);
    }
}
