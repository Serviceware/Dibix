using System.Diagnostics;
using System.Threading.Tasks;
using Dibix.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Dibix.Tests
{
    [TestClass]
    public sealed class TestCaseActivityTest : TestBase
    {
        [TestMethod]
        public async Task TestCaseActivity_CarriesTestCaseNameBaggage()
        {
            const string expected = "Dibix.Tests.TestCaseActivityTest.TestCaseActivity_CarriesTestCaseNameBaggage";
            Assert.AreEqual(expected, Activity.Current?.GetBaggageItem("test.case.name"));

            await Task.Yield();

            Assert.AreEqual(expected, Activity.Current?.GetBaggageItem("test.case.name"));
        }
    }
}