using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Blacktop.Core.Physics;
using Xunit;

namespace Blacktop.Core.Tests
{
    public sealed class ArchitectureGuardrailTests
    {
        private static string FindRepoRoot()
        {
            DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "BlacktopSyndicate.sln")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new InvalidOperationException("Could not locate repository root containing BlacktopSyndicate.sln.");
        }

        [Fact]
        public void CoreAssembly_HasZeroUnityEngineReferences()
        {
            Assembly coreAssembly = typeof(VehicleSimulation).Assembly;
            AssemblyName[] refs = coreAssembly.GetReferencedAssemblies();

            Assert.DoesNotContain(refs, r =>
                r.Name != null &&
                (r.Name.StartsWith("UnityEngine", StringComparison.OrdinalIgnoreCase) ||
                 r.Name.StartsWith("UnityEditor", StringComparison.OrdinalIgnoreCase)));
        }

        [Fact]
        public void CoreAsmdef_EnforcesNoEngineReferencesTrue()
        {
            string repoRoot = FindRepoRoot();
            string asmdefPath = Path.Combine(repoRoot, "core", "Runtime", "Blacktop.Core.asmdef");
            Assert.True(File.Exists(asmdefPath), $"Expected asmdef at {asmdefPath}");

            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(asmdefPath));
            Assert.True(doc.RootElement.TryGetProperty("noEngineReferences", out JsonElement prop));
            Assert.True(prop.GetBoolean(), "Blacktop.Core.asmdef must enforce noEngineReferences: true (ARCH-01).");
        }

        [Fact]
        public void CoreSourceFiles_ContainNoUnityImportsAndNoModeBranchingInPhysicsSolver()
        {
            string repoRoot = FindRepoRoot();
            string coreRuntimeDir = Path.Combine(repoRoot, "core", "Runtime");
            string[] csFiles = Directory.GetFiles(coreRuntimeDir, "*.cs", SearchOption.AllDirectories);
            Assert.NotEmpty(csFiles);

            foreach (string file in csFiles)
            {
                string content = File.ReadAllText(file);
                Assert.DoesNotContain("using UnityEngine", content, StringComparison.Ordinal);
                Assert.DoesNotContain("MonoBehaviour", content, StringComparison.Ordinal);
            }

            // PHYS-01 Guardrail: solver files under Physics/ must never branch on ProfileId strings
            string physicsDir = Path.Combine(coreRuntimeDir, "Physics");
            foreach (string physicsFile in Directory.GetFiles(physicsDir, "*.cs", SearchOption.AllDirectories))
            {
                string content = File.ReadAllText(physicsFile);
                Assert.DoesNotContain("ProfileId", content, StringComparison.Ordinal);
                Assert.DoesNotContain("CompetitiveId", content, StringComparison.Ordinal);
                Assert.DoesNotContain("StreetActionId", content, StringComparison.Ordinal);
            }
        }

        [Fact]
        public void CoreDirectory_RemainsCleanOfBinAndObjFoldersForUnityPackageImport()
        {
            string repoRoot = FindRepoRoot();
            string coreDir = Path.Combine(repoRoot, "core");

            Assert.False(Directory.Exists(Path.Combine(coreDir, "bin")), "core/bin must not exist (isolated via Directory.Build.props).");
            Assert.False(Directory.Exists(Path.Combine(coreDir, "obj")), "core/obj must not exist (isolated via Directory.Build.props).");
        }
    }
}
