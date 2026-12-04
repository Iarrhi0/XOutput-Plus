using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XOutput.Tools.Tests
{
    [TestClass()]
    public class GameControllerDbTests
    {
        [DataRow("03000000300f00000a01000000000000", 0x0f30, 0x010a)]
        [DataRow("03005036790000000600000000000000", 0x0079, 0x0006)]
        [DataRow("6d0419c2000000000000504944564944", 0x046d, 0xc219)]
        [DataTestMethod]
        public void ReadsVendorAndProductIds(string guid, int vendor, int product)
        {
            Assert.IsTrue(GameControllerDb.TryReadIds(guid, out int vid, out int pid));
            Assert.AreEqual(vendor, vid);
            Assert.AreEqual(product, pid);
        }

        [TestMethod]
        public void RejectsBadGuid()
        {
            Assert.IsFalse(GameControllerDb.TryReadIds("xinput", out _, out _));
        }

        [TestMethod]
        public void PicksSameNameThenMajority()
        {
            var db = new GameControllerDb();
            db.Parse(new[]
            {
                "03000000790000000600000000000000,Pad One,a:b2,b:b1,rightx:a2~,platform:Windows,",
                "03000000790000000600000000000000,Pad Two,a:b2,b:b1,rightx:a2,platform:Windows,",
                "03000000790000000600000000000000,Pad Three,crc:1234,a:b0,b:b1,rightx:a2,platform:Windows,",
                "03000000790000000600000000000000,Mac Pad,a:b9,platform:Mac OS X,",
            }, false);
            Assert.AreEqual(1, db.Count);
            Assert.AreEqual("b0", db.Find(0x0079, 0x0006, "pad three").Bindings["a"]);
            var merged = db.Find(0x0079, 0x0006, "Unknown");
            Assert.AreEqual("b2", merged.Bindings["a"]);
            Assert.AreEqual("a2", merged.Bindings["rightx"]);
            Assert.IsFalse(merged.Bindings.ContainsKey("crc"));
        }

        [TestMethod]
        public void PreferredFileWins()
        {
            var db = new GameControllerDb();
            db.Parse(new[] { "03000000790000000600000000000000,Mine,a:b5," }, true);
            db.Parse(new[] { "03000000790000000600000000000000,Embedded,a:b2," }, false);
            Assert.AreEqual("b5", db.Find(0x0079, 0x0006, "x").Bindings["a"]);
        }

        [TestMethod]
        public void EmbeddedDatabaseIsLoaded()
        {
            Assert.IsTrue(GameControllerDb.Instance.Count > 800, "models: " + GameControllerDb.Instance.Count);
            var generic = GameControllerDb.Instance.Find(0x0079, 0x0006, "Generic   USB  Joystick");
            Assert.IsNotNull(generic);
            Assert.AreEqual("b2", generic.Bindings["a"]);
        }
    }
}
