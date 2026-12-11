using NUnit.Framework;
using OpenCity.EditorTools;

namespace OpenCity.Tests
{
    public class PlayerConnectionGuardTests
    {
        const string DevBoot = "player-connection-mode=Listen\nplayer-connection-guid=2557973949\nplayer-connection-debug=1\n"
            + "player-connection-project-name=OpenCity\nplayer-connection-ip=192.168.50.175\nplayer-connection-ip=100.81.144.91\n"
            + "gfx-enable-gfx-jobs=1\nwait-for-managed-debugger=1\nbuild-guid=8a29\n";

        [Test]
        public void DevelopmentBootConfigListensOnLoopbackOnly()
        {
            string text = PlayerConnectionGuard.LoopbackOnly(DevBoot);
            StringAssert.Contains("player-connection-listen-address=127.0.0.1\n", text);
            StringAssert.Contains("player-connection-multicast=false\n", text);
            StringAssert.Contains("player-connection-debug=0\n", text);
            StringAssert.Contains("wait-for-managed-debugger=0\n", text);
            StringAssert.DoesNotContain("player-connection-ip=", text);
            StringAssert.DoesNotContain("player-connection-debug=1", text);
            StringAssert.Contains("player-connection-mode=Listen\n", text);
            StringAssert.Contains("gfx-enable-gfx-jobs=1\n", text);
            Assert.AreEqual(text, PlayerConnectionGuard.LoopbackOnly(text), "idempotent");
        }

        [Test]
        public void ReleaseBootConfigIsLeftAlone()
        {
            const string release = "gfx-enable-gfx-jobs=1\nwait-for-native-debugger=0\nbuild-guid=94\n";
            Assert.AreEqual(release, PlayerConnectionGuard.LoopbackOnly(release));
        }

        [Test]
        public void BootConfigSitsInTheDataFolder()
        {
            // Path.GetDirectoryName gives the platform's separator; compare with forward slashes.
            Assert.AreEqual("Builds/win64dev/OpenCity_Data/boot.config",
                PlayerConnectionGuard.BootConfigOf("Builds/win64dev/OpenCity.exe").Replace('\\', '/'));
        }
    }
}
