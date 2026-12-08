using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Dibix.Http.Host.Tests
{
    [TestClass]
    public sealed class BaggageSpanAttributeEnricherTests
    {
        private static readonly BaggageSpanAttributeEnricher Enricher = new BaggageSpanAttributeEnricher(["test.case.name"]);

        [TestMethod]
        public void Enrich_AllowedKey_RecordsAttribute()
        {
            Activity activity = Enrich("test.case.name=MyTests.TC_1_Login");

            Assert.AreEqual("MyTests.TC_1_Login", activity.GetTagItem("test.case.name"));
        }

        [TestMethod]
        public void Enrich_KeyNotAllowed_DoesNotRecordAttribute()
        {
            Activity activity = Enrich("tenant=1,test.case.name=MyTests.TC_1_Login");

            Assert.IsNull(activity.GetTagItem("tenant"));
            Assert.AreEqual("MyTests.TC_1_Login", activity.GetTagItem("test.case.name"));
        }

        [TestMethod]
        public void Enrich_KeyWithDifferentCase_DoesNotRecordAttribute()
        {
            Activity activity = Enrich("Test.Case.Name=MyTests.TC_1_Login");

            Assert.IsNull(activity.GetTagItem("Test.Case.Name"));
            Assert.IsNull(activity.GetTagItem("test.case.name"));
        }

        [TestMethod]
        public void Enrich_EncodedValue_RecordsDecodedValue()
        {
            Activity activity = Enrich("test.case.name=My%20Tests");

            Assert.AreEqual("My Tests", activity.GetTagItem("test.case.name"));
        }

        [TestMethod]
        public void Enrich_LongValue_TruncatesValue()
        {
            Activity activity = Enrich($"test.case.name={new string('a', BaggageSpanAttributeEnricher.MaxValueLength + 1)}");

            Assert.AreEqual(new string('a', BaggageSpanAttributeEnricher.MaxValueLength), activity.GetTagItem("test.case.name"));
        }

        [TestMethod]
        public void Enrich_NoBaggageHeader_DoesNotRecordAttribute()
        {
            Activity activity = Enrich(baggage: null);

            Assert.IsNull(activity.GetTagItem("test.case.name"));
        }

        private static Activity Enrich(string? baggage)
        {
            HttpContext httpContext = new DefaultHttpContext();
            if (baggage != null)
                httpContext.Request.Headers["baggage"] = baggage;

            Activity activity = new Activity("Test");
            Enricher.Enrich(activity, httpContext.Request);
            return activity;
        }
    }
}