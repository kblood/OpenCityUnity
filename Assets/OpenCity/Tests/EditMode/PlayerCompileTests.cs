using System.Diagnostics;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build.Player;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane test-diet: the player's scripts compile without the editor's defines, as the build compiles them. A using of UnityEditor
    /// outside an editor assembly, or code behind UNITY_EDITOR that the player needs, was found by a whole IL2CPP build before (minutes); the compiler finds
    /// it here. What only a build shows (IL2CPP itself, stripping, shaders, scenes) stays with the build.
    /// </summary>
    public class PlayerCompileTests
    {
        [Test]
        public void ThePlayersScriptsCompile()
        {
            const string folder = "Temp/PlayerCompileTests";
            var clock = Stopwatch.StartNew();
            var result = PlayerBuildInterface.CompilePlayerScripts(new ScriptCompilationSettings { target = BuildTarget.StandaloneWindows64, group = BuildTargetGroup.Standalone, options = ScriptCompilationOptions.None }, folder);
            int count = result.assemblies?.Count ?? 0;
            TestContext.WriteLine($"[compile] {count} player assemblies in {clock.Elapsed.TotalSeconds:0.0} s");
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Assert.Greater(count, 0, "the player's scripts do not compile: see error CS in the editor log");
            CollectionAssert.Contains(result.assemblies.Select(Path.GetFileName), "OpenCity.Session.dll");
        }
    }
}
