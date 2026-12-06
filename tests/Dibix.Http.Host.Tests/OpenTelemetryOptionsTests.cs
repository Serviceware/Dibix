using System;
using Dibix.Hosting.Abstractions.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenTelemetry.Exporter;

namespace Dibix.Http.Host.Tests
{
    [TestClass]
    public sealed class OpenTelemetryOptionsTests
    {
        [TestMethod]
        public void GetExportProtocol_Default_ReturnsGrpc()
        {
            OpenTelemetryOptions options = new OpenTelemetryOptions();

            Assert.AreEqual(OtlpExportProtocol.Grpc, options.GetExportProtocol());
        }

        [TestMethod]
        [DataRow("grpc", OtlpExportProtocol.Grpc)]
        [DataRow("http/protobuf", OtlpExportProtocol.HttpProtobuf)]
        public void GetExportProtocol_SupportedProtocol_ReturnsExpectedProtocol(string protocol, OtlpExportProtocol expected)
        {
            OpenTelemetryOptions options = new OpenTelemetryOptions { Protocol = protocol };

            Assert.AreEqual(expected, options.GetExportProtocol());
        }

        [TestMethod]
        [DataRow("")]
        [DataRow("GRPC")]
        [DataRow("http/json")]
        public void GetExportProtocol_UnsupportedProtocol_Throws(string protocol)
        {
            OpenTelemetryOptions options = new OpenTelemetryOptions { Protocol = protocol };

            InvalidOperationException exception = Assert.ThrowsExactly<InvalidOperationException>(() => options.GetExportProtocol());
            Assert.AreEqual($"Unsupported OTLP export protocol '{protocol}' configured in 'OpenTelemetry:Protocol'. Supported values: grpc, http/protobuf", exception.Message);
        }
    }
}