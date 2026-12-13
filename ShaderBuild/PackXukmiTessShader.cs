using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using LZ4;
using UnityPlugin;

// The geometry programs come from xukmi's KKShadersPlus (MIT, see KKShadersPlus-LICENSE.txt).
internal static class PackXukmiTessShader
{
    private const string Address = "assets/bodycum/xukmi_tess_projection.shader";
    private const string ShaderName = "Hidden/BodyCum/XukmiTessProjection";
    private const string BundleName = "bodycum_xukmi_tess";
    private const long SourceId = 5090670607128786499L;
    private const long ReflectId = -8203981274456361921L;
    private const long KkutsTessId = -3596727507477231712L;
    private static readonly string[] Vectors = PackHairShader.SkinVectors;
    private static readonly string[] Textures = PackHairShader.SkinTextures;

    public static int Main(string[] args)
    {
        if (args.Length < 4 || args.Length > 5 || (args.Length == 5 && args[4] != "--kkuts"))
        {
            Console.Error.WriteLine("Usage: PackXukmiTessShader <SB3Utility> <source bundle> <skin HLSL> <output> [--kkuts]");
            return 2;
        }
        Sb3UtilityLoader.Register(args[0]);
        try
        {
            Pack(args[1], args[2], args[3], args.Length == 5);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Pack(string bundlePath, string hlslPath, string output, bool kkuts)
    {
        var sourceName = kkuts ? "KKUTS_Tess" : "xukmi/SkinPlusTess";
        var shaderName = kkuts ? "Hidden/BodyCum/KkutsTessProjection" : ShaderName;
        var address = kkuts ? "assets/bodycum/kkuts_tess_projection.shader" : Address;
        var bundleName = kkuts ? "bodycum_kkuts_tess" : BundleName;
        var geometryCount = kkuts ? 16 : 12;
        using (var original = new UnityParser(bundlePath))
        using (var standalone = new UnityParser(original))
        {
            if (original.Cabinet.Version != "5.6.2f1")
                throw new InvalidDataException("Expected a Unity 5.6.2f1 bundle for " + sourceName + ".");
            Shader shader = original.Cabinet.LoadComponent(kkuts ? KkutsTessId : SourceId);
            if (shader == null || shader.m_ParsedForm.m_Name != sourceName)
                throw new InvalidDataException("Source shader is missing: " + sourceName + ".");

            var pass = ForwardPass(shader);
            var geometry = GeometryPrograms(pass).ToArray();
            var originalPrograms = ReadD3D11(shader);
            if (geometry.Length != geometryCount)
                throw new InvalidDataException("Unexpected forward geometry in " + sourceName + ".");
            if (!kkuts)
                VerifyReflectionGeometry(original.Cabinet, pass, geometry, originalPrograms);

            var programs = new List<byte[]>();
            foreach (var entry in geometry)
            {
                programs.Add(Program(originalPrograms, entry));
                entry.m_BlobIndex = (uint)(programs.Count - 1);
            }
            var names = pass.m_NameIndices.ToDictionary(pair => pair.Key, pair => pair.Value);
            var next = names.Values.Max() + 1;
            foreach (var name in Vectors.Concat(Textures))
                names.Add(name, next++);
            pass.m_NameIndices = names.OrderBy(pair => pair.Key, StringComparer.Ordinal).ToList();
            var hlsl = PackHairShader.ReadProjectionSource(hlslPath, true, false);
            foreach (var pixel in pass.progFragment.m_SubPrograms)
            {
                var template = new PackedD3D11Program(Program(originalPrograms, pixel));
                if (template.Type != PackedD3D11Program.PixelSm50)
                    throw new InvalidDataException("Unexpected pixel program type in " + sourceName + ".");
                var hasScreenShadows = template.HasKeyword("SHADOWS_SCREEN");
                var define = kkuts ? "#define KKUTS_TESS\n" : "#define XUKMI_TESS\n";
                var code = Dxbc.Compile(define + (hasScreenShadows ? "#define SHADOWS_SCREEN\n" : "") + hlsl);
                var listing = Dxbc.Disassemble(code);
                var uvInput = kkuts ? "v1.xy" : "v2.xy";
                var normalInput = kkuts ? "v4.xyz" : hasScreenShadows ? "v6.xyz" : "v5.xyz";
                if (!listing.Contains("dcl_input_ps linear " + uvInput) ||
                    !listing.Contains("dcl_input_ps linear " + normalInput))
                    throw new InvalidDataException("The BodyCum pixel inputs differ from the domain outputs of " + sourceName + ".");

                var globals = pixel.m_Parameters.m_ConstantBuffers.Single(b => b.m_NameIndex == names["$Globals"]);
                var vectorType = globals.m_VectorParams.First().m_Type;
                PackHairShader.SetupPixelBindings(pixel.m_Parameters, names, vectorType, standalone.Cabinet.VersionNumber, Vectors, Textures);
                var program = ReplacePixel(template, code);
                PackHairShader.ValidatePixelSamplerBindings(program, pixel.m_Parameters, names, Textures);
                programs.Add(program);
                pixel.m_BlobIndex = (uint)(programs.Count - 1);
            }

            var parsed = shader.m_ParsedForm;
            AddOverlayProperties(parsed);
            var subShader = parsed.m_SubShaders.Single(s => s.m_Passes.Contains(pass));
            subShader.m_Passes.Clear();
            subShader.m_Passes.Add(pass);
            parsed.m_SubShaders.Clear();
            parsed.m_SubShaders.Add(subShader);
            PackHairShader.SetOverlayState(pass, true);
            // KKUTS face coverage follows the native pass's diffuse and channel cutouts.
            pass.m_State.zTest.val = kkuts ? 3 : 4; // Equal for KKUTS, LessEqual for Xukmi.
            parsed.m_Name = shaderName;
            parsed.m_CustomEditorName = string.Empty;
            parsed.m_FallbackName = string.Empty;
            parsed.m_Dependencies.Clear();
            shader.m_Dependencies.Clear();

            var blob = ShaderProgramTable.Write(programs);
            shader.compressedBlob = LZ4Codec.EncodeHC(blob, 0, blob.Length);
            shader.platforms.Clear();
            shader.platforms.Add(4);
            shader.offsets.Clear();
            shader.offsets.Add(0);
            shader.compressedLengths.Clear();
            shader.compressedLengths.Add((uint)shader.compressedBlob.Length);
            shader.decompressedLengths.Clear();
            shader.decompressedLengths.Add((uint)blob.Length);
            standalone.Cabinet.References.Clear();
            ShaderBundleWriter.Write(original, standalone, shader, bundleName, address, output);
        }
        using (var check = new UnityParser(output))
        {
            Shader shader = check.Cabinet.LoadComponent(ShaderBundleWriter.ShaderPathId);
            var pass = ForwardPass(shader);
            if (shader.m_ParsedForm.m_Name != shaderName || check.Cabinet.Bundle.m_Container.Single().Key != address ||
                pass.progFragment.m_SubPrograms.Count != 4 || GeometryPrograms(pass).Count() != geometryCount)
                throw new InvalidDataException("The BodyCum bundle did not round-trip: " + sourceName + ".");
        }
        Console.WriteLine("Verified " + Path.GetFullPath(output));
    }

    private static void VerifyReflectionGeometry(AssetCabinet cabinet, SerializedPass pass,
        SerializedSubProgram[] geometry, byte[] programs)
    {
        Shader reflect = cabinet.LoadComponent(ReflectId);
        if (reflect == null || reflect.m_ParsedForm.m_Name != "xukmi/SkinPlusTessReflect")
            throw new InvalidDataException("Vanilla Plus Tess Reflect shader is missing.");
        var reflectionPass = ForwardPass(reflect);
        var reflectionGeometry = GeometryPrograms(reflectionPass).ToArray();
        var reflectPrograms = ReadD3D11(reflect);
        if (geometry.Length != reflectionGeometry.Length ||
            !pass.m_NameIndices.SequenceEqual(reflectionPass.m_NameIndices) ||
            geometry.Zip(reflectionGeometry, (a, b) => Program(programs, a).SequenceEqual(Program(reflectPrograms, b)))
                .Any(same => !same))
            throw new InvalidDataException("The two Tess shaders no longer share their forward geometry.");
    }

    private static SerializedPass ForwardPass(Shader shader)
    {
        return shader.m_ParsedForm.m_SubShaders.SelectMany(s => s.m_Passes).Single(p => p.m_State.m_Name == "FORWARD");
    }

    private static IEnumerable<SerializedSubProgram> GeometryPrograms(SerializedPass pass)
    {
        return pass.progVertex.m_SubPrograms.Concat(pass.progHull.m_SubPrograms).Concat(pass.progDomain.m_SubPrograms);
    }

    private static byte[] Program(byte[] blob, SerializedSubProgram program)
    {
        return ShaderProgramTable.Read(blob, (int)program.m_BlobIndex);
    }

    private static byte[] ReadD3D11(Shader shader)
    {
        var i = shader.platforms.IndexOf(4);
        if (i < 0) throw new InvalidDataException("Missing Direct3D 11 programs in " + shader.m_ParsedForm.m_Name + ".");
        return LZ4Codec.Decode(shader.compressedBlob, (int)shader.offsets[i], (int)shader.compressedLengths[i],
            (int)shader.decompressedLengths[i]);
    }

    private static byte[] ReplacePixel(PackedD3D11Program template, byte[] code)
    {
        using (var stream = new MemoryStream())
        using (var writer = new BinaryWriter(stream))
        {
            template.WriteBytecode(writer, code, (byte)Textures.Length, 1, keepKeywords: true);
            PackHairShader.WritePixelBindings(writer, Vectors, Textures);
            return stream.ToArray();
        }
    }

    private static void AddOverlayProperties(SerializedShader parsed)
    {
        var props = parsed.m_PropInfo.m_Props;
        var vector = props.Single(p => p.m_Name == "_LiquidTiling");
        var texture = props.Single(p => p.m_Name == "_MainTex");
        foreach (var name in Vectors)
            props.Add(PackHairShader.BuildProperty(vector, name, new float[4]));
        foreach (var name in Textures.Where(name => name != PackHairShader.EyeMaskGlobal))
            props.Add(PackHairShader.BuildProperty(texture, name, new float[4]));
    }
}
