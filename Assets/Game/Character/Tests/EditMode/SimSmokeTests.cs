using Game.Character.Sim;
using NUnit.Framework;

namespace Game.Character.Tests
{
    public class SimSmokeTests
    {
        [Test]
        public void SimAssembly_IsReferenced_AndTickRateIs60Hz()
        {
            Assert.AreEqual(60, SimConstants.TicksPerSecond);
            Assert.AreEqual(1f / 60f, SimConstants.FixedDt);
        }
    }
}
