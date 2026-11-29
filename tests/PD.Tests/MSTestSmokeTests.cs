using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: DoNotParallelize]

namespace PD.Tests;

[TestClass]
public sealed class MSTestSmokeTests
{
    [TestMethod]
    public void TestAssemblyHasExpectedName()
    {
        Assert.AreEqual("PD.Tests", typeof(MSTestSmokeTests).Assembly.GetName().Name);
    }
}
