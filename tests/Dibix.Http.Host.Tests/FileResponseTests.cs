using System;
using System.IdentityModel.Tokens.Jwt;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using Dibix.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Dibix.Http.Host.Tests
{
    [TestClass]
    public sealed partial class FileResponseTests : TestBase
    {
        private static readonly TimeSpan ExpectedMaxAge = TimeSpan.FromDays(365d);

        [TestMethod]
        [Endpoint(ActionName = "Anonymous", Anonymous = true, ReturnsResult = true, CachedFileResponse = true)]
        public async Task InvokeEndpoint_WithCachedFileResponse_Anonymous_ReturnsPublicCacheControl()
        {
            HttpClient client = TestApplicationFactory.Instance.CreateClient();

            HttpResponseMessage responseMessage = await client.FileResponseTests_InvokeEndpoint_WithCachedFileResponse_Anonymous_ReturnsPublicCacheControl_Endpoint().ConfigureAwait(false);

            Assert.AreEqual(HttpStatusCode.OK, responseMessage.StatusCode);
            CacheControlHeaderValue? cacheControl = responseMessage.Headers.CacheControl;
            Assert.IsNotNull(cacheControl);
            Assert.IsTrue(cacheControl.Public, "Cache-Control: public");
            Assert.IsFalse(cacheControl.Private, "Cache-Control: private");
            Assert.AreEqual(ExpectedMaxAge, cacheControl.MaxAge);
            Assert.IsTrue(cacheControl.Extensions.Contains(new NameValueHeaderValue("immutable")), "Cache-Control: immutable");
            Assert.IsFalse(responseMessage.Headers.Vary.Contains("Authorization"), "Vary: Authorization");
        }
        internal static partial object InvokeEndpoint_WithCachedFileResponse_Anonymous_ReturnsPublicCacheControl_Endpoint(IDatabaseAccessorFactory databaseAccessorFactory) => CreateFileEntity();

        [TestMethod]
        [Endpoint(ActionName = "Authenticated", ReturnsResult = true, CachedFileResponse = true)]
        public async Task InvokeEndpoint_WithCachedFileResponse_Authenticated_ReturnsPrivateCacheControlWithVaryAuthorization()
        {
            HttpClient client = TestApplicationFactory.Instance.CreateClient();
            string bearerToken = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken());
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);

            HttpResponseMessage responseMessage = await client.FileResponseTests_InvokeEndpoint_WithCachedFileResponse_Authenticated_ReturnsPrivateCacheControlWithVaryAuthorization_Endpoint().ConfigureAwait(false);

            Assert.AreEqual(HttpStatusCode.OK, responseMessage.StatusCode);
            CacheControlHeaderValue? cacheControl = responseMessage.Headers.CacheControl;
            Assert.IsNotNull(cacheControl);
            Assert.IsTrue(cacheControl.Private, "Cache-Control: private");
            Assert.IsFalse(cacheControl.Public, "Cache-Control: public");
            Assert.AreEqual(ExpectedMaxAge, cacheControl.MaxAge);
            Assert.IsTrue(cacheControl.Extensions.Contains(new NameValueHeaderValue("immutable")), "Cache-Control: immutable");
            Assert.IsTrue(responseMessage.Headers.Vary.Contains("Authorization"), "Vary: Authorization");
        }
        internal static partial object InvokeEndpoint_WithCachedFileResponse_Authenticated_ReturnsPrivateCacheControlWithVaryAuthorization_Endpoint(IDatabaseAccessorFactory databaseAccessorFactory) => CreateFileEntity();

        private static FileEntity CreateFileEntity() => new FileEntity { Type = "png", FileName = "image.png", Data = new MemoryStream([0x89, 0x50, 0x4E, 0x47]) };
    }
}