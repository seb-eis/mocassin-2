// SPDX-License-Identifier: MIT

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Mocassin.Rendering.Tests;

/// <summary>
/// Offline SPIR-V structural validation and source/SPIR-V hash checks without a GPU or SDK.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ShaderResourceTests
{
    [Fact]
    public void EveryVulkanShaderSpirvIsWellFormedAndEntryPointsBind()
    {
        var assembly = typeof(Mocassin.Rendering.Backend.IRenderBackend).Assembly;
        var names = assembly.GetManifestResourceNames();
        var manifestName = names.Single(name => name.EndsWith("shader-manifest.json", StringComparison.Ordinal));
        using var manifestStream = assembly.GetManifestResourceStream(manifestName)!;
        using var document = JsonDocument.Parse(manifestStream);
        var shaders = document.RootElement.GetProperty("shaders").EnumerateArray().ToArray();
        Assert.NotEmpty(shaders);
        var root = RepositoryPaths.Root;
        foreach (var shader in shaders)
        {
            var spirvName = shader.GetProperty("spirv").GetString()!;
            var resource = names.Single(name => name.EndsWith(spirvName, StringComparison.Ordinal));
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            var bytes = memory.ToArray();
            Assert.Equal(0, bytes.Length % 4);
            Assert.True(bytes.Length >= 20);
            var words = new uint[bytes.Length / 4];
            for (var index = 0; index < words.Length; index++)
            {
                words[index] = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(index * 4, 4));
            }

            Assert.Equal(0x07230203u, words[0]);
            Assert.True(words[1] >= 0x00010000u);
            Assert.True(words[3] >= 4);
            Assert.Contains(words, word => (word & 0xffff) == 15);
            Assert.Contains("main", Encoding.ASCII.GetString(bytes));
            var expectedBinding = shader.GetProperty("bindings")[0].GetInt32();
            var hasBinding = false;
            for (var index = 0; index + 3 < words.Length; index++)
            {
                if ((words[index] & 0xffff) == 71 && (words[index] >> 16) == 4 && words[index + 2] == 33 && words[index + 3] == (uint)expectedBinding)
                {
                    hasBinding = true;
                    break;
                }
            }

            Assert.True(hasBinding, $"{spirvName} is missing descriptor binding {expectedBinding}.");
            Assert.Equal(shader.GetProperty("spirvSha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(bytes)));
            var sourcePath = Path.Combine(
                root,
                "src",
                "dotnet",
                "Mocassin.Rendering",
                "Backend",
                "Vulkan",
                "Shaders",
                shader.GetProperty("source").GetString()!);
            var source = File.ReadAllText(sourcePath);
            Assert.Equal(shader.GetProperty("sourceSha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source))));
        }
    }
}
