using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Dibix.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Moq.Protected;

namespace Dibix.Http.Client.Tests
{
    [TestClass]
    public partial class HttpMessageHandlerTests : TestBase
    {
        [TestMethod]
        [DoNotParallelize] // Sets up individual trace listeners and adds/removes them from the static TraceSource.Listeners collection, which is not thread-safe
        [DataRow(true,  false, DisplayName = $"{nameof(TraceProxyHandler)}(IWebProxy.IsBypassed = False)")]
        [DataRow(true,  true,  DisplayName = $"{nameof(TraceProxyHandler)}(IWebProxy.IsBypassed = True)")]
        [DataRow(false, false, DisplayName = $"{nameof(TraceProxyHandler)}(UseHandler = False)")]
        public async Task TraceProxyHandler(bool useHandler, bool isByPassed)
        {
            (HttpClientHandler _, Func<Task> sendInvoker) = SetupFixture<TraceProxyHttpMessageHandler>(useHandler);

            Mock<TraceListener> traceListener = new Mock<TraceListener>(MockBehavior.Strict);

            traceListener.Setup(x => x.TraceEvent(It.IsAny<TraceEventCache>(), "System.Net", TraceEventType.Information, 0, $"[Proxy] IsBypassed http://localhost/: {isByPassed}", null))
                         .Verifiable(useHandler ? Times.Once : Times.Never);

            TraceSource traceSource = GetProxyTraceSource();
                traceSource.Listeners.Add(traceListener.Object);

                try
                {
                    Mock<IWebProxy> proxy = new Mock<IWebProxy>(MockBehavior.Strict);

                    proxy.Setup(x => x.IsBypassed(new Uri("http://localhost"))).Returns(isByPassed);

                    WebRequest.DefaultWebProxy = proxy.Object;

                    await sendInvoker().ConfigureAwait(false);
                    traceListener.VerifyAll();
                }
                finally
                {
                    traceSource.Listeners.Remove(traceListener.Object);
                }
            }

        [TestMethod]
        [DataRow(false, false, HttpStatusCode.NotFound, false, DisplayName = $"{nameof(EnsureSuccessStatusCodeHandler)}(UseHandler = False)")]
        [DataRow(true,  false, HttpStatusCode.NotFound, true,  DisplayName = $"{nameof(EnsureSuccessStatusCodeHandler)}(HttpStatusCode.NotFound)")]
        [DataRow(true,  false, HttpStatusCode.Created,  false, DisplayName = $"{nameof(EnsureSuccessStatusCodeHandler)}(HttpStatusCode.Created)")]
        [DataRow(true,  false, HttpStatusCode.Found,    true,  DisplayName = $"{nameof(EnsureSuccessStatusCodeHandler)}(HttpStatusCode.Found with AllowAutoRedirect = True)")]
        [DataRow(true,  true,  HttpStatusCode.Found,    false, DisplayName = $"{nameof(EnsureSuccessStatusCodeHandler)}(HttpStatusCode.Found with AllowAutoRedirect = False)")]
        public async Task EnsureSuccessStatusCodeHandler(bool useHandler, bool disableAutoRedirect, HttpStatusCode statusCode, bool expectException)
        {
            (HttpClientHandler _, Func<Task> sendInvoker) = SetupFixture<EnsureSuccessStatusCodeHttpMessageHandler>(useHandler, statusCode: statusCode, disableAutoRedirect: disableAutoRedirect);
            try
            {
                await sendInvoker().ConfigureAwait(false);
            }
            catch (HttpException httpException) when(expectException)
            {
                Assert.AreEqual(statusCode, httpException.StatusCode, "httpException.StatusCode");
                return;
            }

            if (expectException)
                Assert.Fail($"Expected {nameof(HttpException)}, but none was thrown");
        }

      //[TestMethod]
      //[Ignore("The TimeoutHttpMessageHandler is not stable enough and currently requires updating the Timeout on the HttpClient which is not ideal")]
      //[DataRow(false, "System.Threading.Tasks.TaskCanceledException: The request was canceled due to the configured HttpClient.Timeout of 0.001 seconds elapsing.", DisplayName = "UseHandler = False")]
      //[DataRow(true, "System.TimeoutException: Timeout for HTTP request has been reached: 00:00:00.0010000", DisplayName = "UseHandler = True")]
      //public async Task TimeoutHandler(bool useHandler, string expectedException)
      //{
      //    CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
      //    TimeSpan timeout = TimeSpan.FromMilliseconds(1000d);
      //
      //    TimeoutHttpMessageHandler CreateHandler()
      //    {
      //        Mock<DelegatingHandler> innerHandler = new Mock<DelegatingHandler>(MockBehavior.Strict);
      //
      //        innerHandler.Protected()
      //                    .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
      //                    .Returns(async (HttpRequestMessage requestMessage, CancellationToken _) =>
      //                    {
      //                        // We deliberately not passing the cancellation token to provoke the cancellation within the HttpClient and not within our test
      //                        await Task.Delay(2000).ConfigureAwait(false);
      //
      //                        HttpResponseMessage responseMessage = new HttpResponseMessage(HttpStatusCode.OK)
      //                        {
      //                            RequestMessage = requestMessage,
      //                            Content = new ByteArrayContent(Array.Empty<byte>())
      //                        };
      //                        return responseMessage;
      //                    });
      //
      //        return new TimeoutHttpMessageHandler
      //        {
      //            Timeout = timeout,
      //            InnerHandler = innerHandler.Object
      //        };
      //    }
      //
      //    ;
      //
      //    void ConfigureClient(HttpClient client) => client.Timeout = timeout;
      //
      //    (HttpClientHandler _, Func<Task> sendInvoker) = SetupFixture(useHandler, CreateHandler, configureClient: ConfigureClient);
      //    try
      //    {
      //        await sendInvoker().ConfigureAwait(false);
      //    }
      //    catch (Exception exception)
      //    {
      //        Assert.AreEqual(expectedException, $"{exception.GetType()}: {exception.Message}");
      //        return;
      //    }
      //
      //    Assert.Fail("Expected exception, but none was thrown");
      //}

        [TestMethod]
        [DataRow(false, DisplayName = $"{nameof(TracingHandler)}(UseHandler = False)")]
        [DataRow(true, DisplayName = $"{nameof(TracingHandler)}(UseHandler = True)")]
        public async Task TracingHandler(bool useHandler)
        {
            Mock<HttpRequestTracer> tracer = new Mock<HttpRequestTracer>(MockBehavior.Strict);

            IProtectedMock<HttpRequestTracer> protectedMock = tracer.Protected();
            protectedMock.Setup<Task>("TraceRequestAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<HttpRequestTrace>()).Returns(Task.CompletedTask);
            protectedMock.Setup<Task>("TraceResponseAsync", ItExpr.IsAny<HttpResponseMessage>(), ItExpr.IsAny<HttpRequestTrace>()).Returns(Task.CompletedTask);

            (HttpClientHandler _, Func<Task> sendInvoker) = SetupFixture(useHandler, () => new TracingHttpMessageHandler(tracer.Object));
            await sendInvoker().ConfigureAwait(false);

            protectedMock.Verify("TraceRequestAsync", useHandler ? Times.Once() : Times.Never(), ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<HttpRequestTrace>());
            protectedMock.Verify("TraceResponseAsync", useHandler ? Times.Once() : Times.Never(), ItExpr.IsAny<HttpResponseMessage>(), ItExpr.IsAny<HttpRequestTrace>());
        }

        [TestMethod]
        [DataRow(false, false, null,                                        DisplayName = $"{nameof(BaggagePropagationHandler)}(Without activity)")]
        [DataRow(true,  false, null,                                        DisplayName = $"{nameof(BaggagePropagationHandler)}(Without baggage)")]
        [DataRow(true,  true,  "k=v,test.case.name=My%20test%2C%20%3D%231", DisplayName = $"{nameof(BaggagePropagationHandler)}(With baggage)")]
        public async Task BaggagePropagationHandler(bool useActivity, bool useBaggage, string? expectedHeader)
        {
            // Detach from the test case activity started by TestBase, which carries baggage of its own
            Activity.Current = null;

            using Activity? activity = useActivity ? new Activity("Test").Start() : null;
            if (useBaggage)
            {
                activity!.AddBaggage("test.case.name", "My test, =#1");
                activity.AddBaggage("k", "v");
            }

            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, "http://localhost");
            await SendBaggagePropagationRequest(request).ConfigureAwait(false);

            string? actualHeader = request.Headers.TryGetValues("baggage", out IEnumerable<string>? values) ? String.Join(",", values) : null;
            Assert.AreEqual(expectedHeader, actualHeader);
        }

        [TestMethod]
        public async Task BaggagePropagationHandler_ExistingHeaderIsKept()
        {
            using Activity activity = new Activity("Test").Start();
            activity.AddBaggage("k", "v");

            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, "http://localhost");
            request.Headers.Add("baggage", "existing=1");
            await SendBaggagePropagationRequest(request).ConfigureAwait(false);

            Assert.AreEqual("existing=1", String.Join(",", request.Headers.GetValues("baggage")));
        }

        private static async Task SendBaggagePropagationRequest(HttpRequestMessage request)
        {
            Mock<HttpMessageHandler> innerHandler = new Mock<HttpMessageHandler>(MockBehavior.Strict);

            innerHandler.Protected()
                        .Setup<Task<HttpResponseMessage>>("SendAsync", request, ItExpr.IsAny<CancellationToken>())
                        .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.OK));

            HttpMessageInvoker invoker = new HttpMessageInvoker(new BaggagePropagationHttpMessageHandler { InnerHandler = innerHandler.Object });
            using HttpResponseMessage _ = await invoker.SendAsync(request, CancellationToken.None).ConfigureAwait(false);
        }
    }
}