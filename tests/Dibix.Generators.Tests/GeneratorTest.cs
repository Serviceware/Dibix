using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Dibix.Sdk.CodeAnalysis;
using Dibix.Testing;
using Dibix.Testing.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace Dibix.Generators.Tests
{
    [TestClass]
    public sealed class GeneratorTest : TestBase
    {
        [TestMethod]
        public void TestMethodGenerator()
        {
            SyntaxTree syntaxTree = CSharpSyntaxTree.ParseText("[assembly: Dibix.Testing.TestMethodGeneration(typeof(Dibix.Sdk.CodeAnalysis.SqlCodeAnalysisRule), \"Dibix.Generators.Tests\")]");
            Assembly systemRuntimeAssembly = AppDomain.CurrentDomain.GetAssemblies().Single(x => x.GetName().Name == "System.Runtime");
            CSharpCompilation inputCompilation = CSharpCompilation.Create(null)
                                                                  .WithOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
                                                                  .AddReference<Type>()
                                                                  .AddReference<TestMethodAttribute>()
                                                                  .AddReference<SqlCodeAnalysisRule>()
                                                                  .AddReferences(MetadataReference.CreateFromFile(systemRuntimeAssembly.Location))
                                                                  .AddSyntaxTrees(syntaxTree);

            // At this state the compilation isn't valid because the generator will add the post initialization outputs that are used within this compilation
            //RoslynUtility.VerifyCompilation(inputCompilation);

            IIncrementalGenerator generator = new TestMethodGenerator();
            GeneratorDriver driver = CSharpGeneratorDriver.Create(generator);

            driver = driver.RunGeneratorsAndUpdateCompilation(inputCompilation, out Compilation outputCompilation, out ImmutableArray<Diagnostic> diagnostics);

            GeneratorDriverRunResult runResult = driver.GetRunResult();
            RoslynUtility.VerifyCompilation(runResult.Diagnostics);
            Assert.HasCount(1, runResult.Results);
            RoslynUtility.VerifyCompilation(runResult.Results[0]);
            IList<SyntaxTree> syntaxTrees = outputCompilation.SyntaxTrees.ToArray();
            Assert.AreEqual(inputCompilation.SyntaxTrees[0], syntaxTrees[0]);

            string[] expectedFiles =
            [
                "Microsoft.CodeAnalysis.EmbeddedAttribute.cs",
                "TestMethodGenerationAttribute.g.cs",
                "SqlCodeAnalysisRuleTests.g.cs"
            ];
            for (int i = 1; i < syntaxTrees.Count; i++)
            {
                SyntaxTree outputSyntaxTree = syntaxTrees[i];
                FileInfo outputFile = new FileInfo(outputSyntaxTree.FilePath);
                string actualCode = outputSyntaxTree.ToString();
                AddTestFile(outputFile.Name, actualCode);
                Assert.AreEqual(expectedFiles[i - 1], outputFile.Name);
                string expectedCode = GetEmbeddedResourceContent(outputFile.Name).Replace("%GENERATORVERSION%", GetGeneratorVersion(typeof(TestMethodGenerator)));
                AssertEqual(expectedCode, actualCode, outputName: Path.GetFileNameWithoutExtension(outputFile.Name), extension: outputFile.Extension.TrimStart('.'));
            }

            RoslynUtility.VerifyCompilation(outputCompilation);
            RoslynUtility.VerifyCompilation(diagnostics);

            Assert.HasCount(expectedFiles.Length, runResult.GeneratedTrees);
            Assert.HasCount(expectedFiles.Length, runResult.Results[0].GeneratedSources);
            Assert.HasCount(expectedFiles.Length + 1, syntaxTrees);
        }

        [TestMethod]
        public void EmbeddedResourceAccessorGenerator()
        {
            CSharpCompilation inputCompilation = CSharpCompilation.Create(null)
                                                                  .WithOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
                                                                  .AddReference<Type>();

            RoslynUtility.VerifyCompilation(inputCompilation);

            Mock<AdditionalText> additionalText1 = new Mock<AdditionalText>(MockBehavior.Strict);
            Mock<AdditionalText> additionalText2 = new Mock<AdditionalText>(MockBehavior.Strict);
            Mock<AdditionalText> additionalText3 = new Mock<AdditionalText>(MockBehavior.Strict);
            Mock<AdditionalText> additionalText4 = new Mock<AdditionalText>(MockBehavior.Strict);
            additionalText1.SetupGet(x => x.Path).Returns(Path.Combine(Path.GetDirectoryName(GetType().Assembly.Location)!, "SomeText.yml"));
            additionalText2.SetupGet(x => x.Path).Returns("");
            additionalText3.SetupGet(x => x.Path).Returns("");
            additionalText4.SetupGet(x => x.Path).Returns(Path.Combine(Path.GetDirectoryName(GetType().Assembly.Location)!, "AnotherText.json"));

            Mock<AnalyzerConfigOptions> globalAnalyzerConfigOptions = new Mock<AnalyzerConfigOptions>(MockBehavior.Strict);
            Mock<AnalyzerConfigOptionsProvider> analyzerConfigOptionsProvider = new Mock<AnalyzerConfigOptionsProvider>(MockBehavior.Strict);
            Mock<AnalyzerConfigOptions> fileAnalyzerConfigOptions1 = new Mock<AnalyzerConfigOptions>(MockBehavior.Strict);
            Mock<AnalyzerConfigOptions> fileAnalyzerConfigOptions2 = new Mock<AnalyzerConfigOptions>(MockBehavior.Strict);
            Mock<AnalyzerConfigOptions> fileAnalyzerConfigOptions3 = new Mock<AnalyzerConfigOptions>(MockBehavior.Strict);
            Mock<AnalyzerConfigOptions> fileAnalyzerConfigOptions4 = new Mock<AnalyzerConfigOptions>(MockBehavior.Strict);
            analyzerConfigOptionsProvider.SetupGet(x => x.GlobalOptions).Returns(globalAnalyzerConfigOptions.Object);
            analyzerConfigOptionsProvider.Setup(x => x.GetOptions(additionalText1.Object)).Returns(fileAnalyzerConfigOptions1.Object);
            analyzerConfigOptionsProvider.Setup(x => x.GetOptions(additionalText2.Object)).Returns(fileAnalyzerConfigOptions2.Object);
            analyzerConfigOptionsProvider.Setup(x => x.GetOptions(additionalText3.Object)).Returns(fileAnalyzerConfigOptions3.Object);
            analyzerConfigOptionsProvider.Setup(x => x.GetOptions(additionalText4.Object)).Returns(fileAnalyzerConfigOptions4.Object);
            globalAnalyzerConfigOptions.Setup(x => x.TryGetValue("build_property.rootnamespace", out It.Ref<string?>.IsAny))
                                       .Returns((string _, out string? value) =>
                                       {
                                           value = typeof(GeneratorTest).Namespace;
                                           return true;
                                       });
            fileAnalyzerConfigOptions1.Setup(x => x.TryGetValue("build_metadata.embeddedresource.generateaccessor", out It.Ref<string?>.IsAny))
                                      .Returns((string _, out string? value) =>
                                      {
                                          value = "True";
                                          return true;
                                      });
            fileAnalyzerConfigOptions1.Setup(x => x.TryGetValue("build_metadata.embeddedresource.logicalname", out It.Ref<string?>.IsAny))
                                      .Returns((string _, out string? value) =>
                                      {
                                          value = "SomeText";
                                          return true;
                                      });
            fileAnalyzerConfigOptions1.Setup(x => x.TryGetValue("build_metadata.embeddedresource.accessorname", out It.Ref<string?>.IsAny))
                                      .Returns((string _, out string? value) =>
                                      {
                                          value = null;
                                          return true;
                                      });
            fileAnalyzerConfigOptions2.Setup(x => x.TryGetValue("build_metadata.embeddedresource.generateaccessor", out It.Ref<string?>.IsAny))
                                      .Returns((string _, out string? value) =>
                                      {
                                          value = "False";
                                          return true;
                                      });
            fileAnalyzerConfigOptions2.Setup(x => x.TryGetValue("build_metadata.embeddedresource.logicalname", out It.Ref<string?>.IsAny))
                                      .Returns((string _, out string? value) =>
                                      {
                                          value = null;
                                          return true;
                                      });
            fileAnalyzerConfigOptions2.Setup(x => x.TryGetValue("build_metadata.embeddedresource.accessorname", out It.Ref<string?>.IsAny))
                                      .Returns((string _, out string? value) =>
                                      {
                                          value = null;
                                          return true;
                                      });
            fileAnalyzerConfigOptions3.Setup(x => x.TryGetValue("build_metadata.embeddedresource.generateaccessor", out It.Ref<string?>.IsAny))
                                      .Returns((string _, out string? value) =>
                                      {
                                          value = null;
                                          return false;
                                      });
            fileAnalyzerConfigOptions3.Setup(x => x.TryGetValue("build_metadata.embeddedresource.logicalname", out It.Ref<string?>.IsAny))
                                      .Returns((string _, out string? value) =>
                                      {
                                          value = null;
                                          return true;
                                      });
            fileAnalyzerConfigOptions3.Setup(x => x.TryGetValue("build_metadata.embeddedresource.accessorname", out It.Ref<string?>.IsAny))
                                      .Returns((string _, out string? value) =>
                                      {
                                          value = "";
                                          return true;
                                      });
            fileAnalyzerConfigOptions4.Setup(x => x.TryGetValue("build_metadata.embeddedresource.generateaccessor", out It.Ref<string?>.IsAny))
                                      .Returns((string _, out string? value) =>
                                      {
                                          value = "True";
                                          return true;
                                      });
            fileAnalyzerConfigOptions4.Setup(x => x.TryGetValue("build_metadata.embeddedresource.logicalname", out It.Ref<string?>.IsAny))
                                      .Returns((string _, out string? value) =>
                                      {
                                          value = "Dibix.Generators.Tests.Resources.AnotherText.json";
                                          return true;
                                      });
            fileAnalyzerConfigOptions4.Setup(x => x.TryGetValue("build_metadata.embeddedresource.accessorname", out It.Ref<string?>.IsAny))
                                      .Returns((string _, out string? value) =>
                                      {
                                          value = "AnotherResource";
                                          return true;
                                      });

            IIncrementalGenerator generator = new EmbeddedResourceAccessorGenerator();
            GeneratorDriver driver = CSharpGeneratorDriver.Create
            (
                generators: EnumerableExtensions.Create(generator.AsSourceGenerator())
              , additionalTexts: EnumerableExtensions.Create(additionalText1.Object, additionalText2.Object, additionalText3.Object, additionalText4.Object)
              , optionsProvider: analyzerConfigOptionsProvider.Object
            );

            driver = driver.RunGeneratorsAndUpdateCompilation(inputCompilation, out Compilation outputCompilation, out ImmutableArray<Diagnostic> diagnostics);

            GeneratorDriverRunResult runResult = driver.GetRunResult();
            RoslynUtility.VerifyCompilation(runResult.Diagnostics);
            Assert.HasCount(1, runResult.Results);
            RoslynUtility.VerifyCompilation(runResult.Results[0]);
            IList<SyntaxTree> syntaxTrees = outputCompilation.SyntaxTrees.ToArray();

            string[] expectedFiles =
            [
                "Resource.g.cs",
                "AnotherResource.g.cs"
            ];
            for (int i = 0; i < syntaxTrees.Count; i++)
            {
                SyntaxTree outputSyntaxTree = syntaxTrees[i];
                FileInfo outputFile = new FileInfo(outputSyntaxTree.FilePath);
                string actualCode = outputSyntaxTree.ToString();
                AddTestFile(outputFile.Name, actualCode);
                Assert.AreEqual(expectedFiles[i], outputFile.Name);
                string expectedCode = GetEmbeddedResourceContent(outputFile.Name).Replace("%GENERATORVERSION%", GetGeneratorVersion(typeof(EmbeddedResourceAccessorGenerator)));
                AssertEqual(expectedCode, actualCode, outputName: Path.GetFileNameWithoutExtension(outputFile.Name), extension: outputFile.Extension.TrimStart('.'));
            }

            RoslynUtility.VerifyCompilation(outputCompilation);
            RoslynUtility.VerifyCompilation(diagnostics);

            Assert.HasCount(expectedFiles.Length, runResult.GeneratedTrees);
            Assert.HasCount(expectedFiles.Length, runResult.Results[0].GeneratedSources);
            Assert.HasCount(expectedFiles.Length, syntaxTrees);
        }

        [TestMethod]
        public void EndpointGenerator()
        {
            SyntaxTree syntaxTree = CSharpSyntaxTree.ParseText("""
                                                               using Dibix;
                                                               using Dibix.Testing;
                                                               using Microsoft.VisualStudio.TestTools.UnitTesting;

                                                               namespace Dibix.Generators.Tests.Tasks1
                                                               {
                                                                   [TestClass]
                                                                   public sealed partial class EndpointTests1
                                                                   {
                                                                       [TestMethod]
                                                                       [Endpoint]
                                                                       public void EndpointTests1_Endpoint1()
                                                                       {
                                                                       }
                                                                       internal static partial void EndpointTests1_Endpoint1_Endpoint(IDatabaseAccessorFactory databaseAccessorFactory) { }
                                                                       
                                                                       [TestMethod]
                                                                       [Endpoint(ActionName = "Endpoint2", Anonymous = true, CachedFileResponse = true)]
                                                                       public void EndpointTests1_Endpoint2()
                                                                       {
                                                                       }
                                                                       internal static partial void EndpointTests1_Endpoint2_Endpoint(IDatabaseAccessorFactory databaseAccessorFactory) { }

                                                                       [TestMethod]
                                                                       [Endpoint(ActionName = "Endpoint3", Compress = true, ReturnsResult = true)]
                                                                       public void EndpointTests1_Endpoint3()
                                                                       {
                                                                       }
                                                                       internal static partial object EndpointTests1_Endpoint3_Endpoint(IDatabaseAccessorFactory databaseAccessorFactory) => new object();
                                                                   }
                                                               }

                                                               namespace Dibix.Generators.Tests.Tasks2
                                                               {
                                                                   [TestClass]
                                                                   public sealed partial class EndpointTests2
                                                                   {
                                                                       [TestMethod]
                                                                       [Endpoint]
                                                                       public void EndpointTests2_Endpoint1()
                                                                       {
                                                                       }
                                                                       internal static partial void EndpointTests2_Endpoint1_Endpoint(IDatabaseAccessorFactory databaseAccessorFactory) { }
                                                                       
                                                                       [TestMethod]
                                                                       [Endpoint(ActionName = "Endpoint2", WithAuthorization = true)]
                                                                       public void EndpointTests2_Endpoint2()
                                                                       {
                                                                       }
                                                                       internal static partial void EndpointTests2_Endpoint2_Endpoint(IDatabaseAccessorFactory databaseAccessorFactory) { }
                                                                       internal static partial void EndpointTests2_Endpoint2_Authorization(IDatabaseAccessorFactory databaseAccessorFactory) { }
                                                                   }
                                                               }
                                                               """);
            Assembly netStandardAssembly = AppDomain.CurrentDomain.GetAssemblies().Single(x => x.GetName().Name == "netstandard");
            Assembly systemRuntimeAssembly = AppDomain.CurrentDomain.GetAssemblies().Single(x => x.GetName().Name == "System.Runtime");
            CSharpCompilation inputCompilation = CSharpCompilation.Create(null)
                                                                  .WithOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
                                                                  .AddReference<Attribute>()
                                                                  .AddReference<TestClassAttribute>()
                                                                  .AddReference<IDatabaseAccessorFactory>()
                                                                  .AddReference<Http.Server.HttpApiDescriptor>()
                                                                  .AddReference<Http.Server.AspNetCore.IHttpActionDelegator>()
                                                                  .AddReference<Microsoft.AspNetCore.Http.HttpContext>()
                                                                  .AddReference<System.Net.Http.HttpClient>()
                                                                  .AddReference<Uri>()
                                                                  .AddReferences(MetadataReference.CreateFromFile(netStandardAssembly.Location))
                                                                  .AddReferences(MetadataReference.CreateFromFile(systemRuntimeAssembly.Location))
                                                                  .AddSyntaxTrees(syntaxTree);

            // At this state the compilation isn't valid because the generator will add the post initialization outputs that are used within this compilation
            //RoslynUtility.VerifyCompilation(inputCompilation);

            Mock<AnalyzerConfigOptionsProvider> analyzerConfigOptionsProvider = new Mock<AnalyzerConfigOptionsProvider>(MockBehavior.Strict);
            Mock<AnalyzerConfigOptions> globalAnalyzerConfigOptions = new Mock<AnalyzerConfigOptions>(MockBehavior.Strict);
            globalAnalyzerConfigOptions.Setup(x => x.TryGetValue("build_property.rootnamespace", out It.Ref<string?>.IsAny))
                                       .Returns((string _, out string? value) =>
                                       {
                                           value = typeof(GeneratorTest).Namespace;
                                           return true;
                                       });
            analyzerConfigOptionsProvider.SetupGet(x => x.GlobalOptions).Returns(globalAnalyzerConfigOptions.Object);

            IIncrementalGenerator generator = new EndpointGenerator();
            GeneratorDriver driver = CSharpGeneratorDriver.Create
            (
                generators: EnumerableExtensions.Create(generator.AsSourceGenerator())
              , optionsProvider: analyzerConfigOptionsProvider.Object
            );

            driver = driver.RunGeneratorsAndUpdateCompilation(inputCompilation, out Compilation outputCompilation, out ImmutableArray<Diagnostic> diagnostics);

            GeneratorDriverRunResult runResult = driver.GetRunResult();
            RoslynUtility.VerifyCompilation(runResult.Diagnostics);
            Assert.HasCount(1, runResult.Results);
            RoslynUtility.VerifyCompilation(runResult.Results[0]);
            IList<SyntaxTree> syntaxTrees = outputCompilation.SyntaxTrees.ToArray();
            Assert.AreEqual(inputCompilation.SyntaxTrees[0], syntaxTrees[0]);

            string[] expectedFiles =
            [
                "Microsoft.CodeAnalysis.EmbeddedAttribute.cs",
                "EndpointAttribute.g.cs",
                "TestHttpApiDescriptor.g.cs",
                "HttpClientExtensions.g.cs",
                "EndpointTests1.g.cs",
                "EndpointTests2.g.cs"
            ];
            for (int i = 1; i < syntaxTrees.Count; i++)
            {
                SyntaxTree outputSyntaxTree = syntaxTrees[i];
                FileInfo outputFile = new FileInfo(outputSyntaxTree.FilePath);
                string actualCode = outputSyntaxTree.ToString();
                AddTestFile(outputFile.Name, actualCode);
                Assert.AreEqual(expectedFiles[i - 1], outputFile.Name);
                string expectedCode = GetEmbeddedResourceContent(outputFile.Name).Replace("%GENERATORVERSION%", GetGeneratorVersion(typeof(EndpointGenerator)));
                AssertEqual(expectedCode, actualCode, outputName: Path.GetFileNameWithoutExtension(outputFile.Name), extension: outputFile.Extension.TrimStart('.'));
            }

            RoslynUtility.VerifyCompilation(outputCompilation);
            RoslynUtility.VerifyCompilation(diagnostics);

            Assert.HasCount(expectedFiles.Length, runResult.GeneratedTrees);
            Assert.HasCount(expectedFiles.Length, runResult.Results[0].GeneratedSources);
            Assert.HasCount(expectedFiles.Length + 1, syntaxTrees);
        }

        [TestMethod]
        public void TestConfigurationGenerator()
        {
            SyntaxTree syntaxTree = CSharpSyntaxTree.ParseText("""
                                                               using System;
                                                               using Dibix.Testing;

                                                               namespace Dibix.Generators.Tests.Tasks
                                                               {
                                                                   public abstract partial class TestConfigurationBase
                                                                   {
                                                                       [LazyValidation]
                                                                       private int? _primitiveTypeProperty;
                                                                       
                                                                       [LazyValidation]
                                                                       private DayOfWeek? _enumProperty;

                                                                       [LazyValidation]
                                                                       private TestConfigurationNested? _nested;
                                                               
                                                                       [LazyValidation]
                                                                       private TestConfigurationReusedWithNoValidation? _reused;
                                                                   }

                                                                   public sealed partial class TestConfigurationNested
                                                                   {
                                                                       [LazyValidation]
                                                                       private string? _nullableReferenceTypeProperty;
                                                                   }

                                                                   public sealed partial class TestConfigurationInherited : TestConfigurationBase
                                                                   {
                                                                       [LazyValidation]
                                                                       private Uri? _primitiveClassProperty;
                                                                   }

                                                                   public sealed partial class TestConfigurationReusedWithNoValidation
                                                                   {
                                                                   }
                                                               }
                                                               """);
            Assembly systemRuntimeAssembly = AppDomain.CurrentDomain.GetAssemblies().Single(x => x.GetName().Name == "System.Runtime");
            CSharpCompilation inputCompilation = CSharpCompilation.Create(null)
                                                                  .WithOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
                                                                  .AddReference<Attribute>()
                                                                  .AddReference<Uri>()
                                                                  .AddReference<ConfigurationPropertyInitializationTracker>()
                                                                  .AddReferences(MetadataReference.CreateFromFile(systemRuntimeAssembly.Location))
                                                                  .AddSyntaxTrees(syntaxTree);

            // At this state the compilation isn't valid because the generator will add the post initialization outputs that are used within this compilation
            //RoslynUtility.VerifyCompilation(inputCompilation);

            Mock<AnalyzerConfigOptionsProvider> analyzerConfigOptionsProvider = new Mock<AnalyzerConfigOptionsProvider>(MockBehavior.Strict);
            Mock<AnalyzerConfigOptions> globalAnalyzerConfigOptions = new Mock<AnalyzerConfigOptions>(MockBehavior.Strict);
            globalAnalyzerConfigOptions.Setup(x => x.TryGetValue("build_property.rootnamespace", out It.Ref<string?>.IsAny))
                                       .Returns((string _, out string? value) =>
                                       {
                                           value = typeof(GeneratorTest).Namespace;
                                           return true;
                                       });
            analyzerConfigOptionsProvider.SetupGet(x => x.GlobalOptions).Returns(globalAnalyzerConfigOptions.Object);

            IIncrementalGenerator generator = new TestConfigurationGenerator();
            GeneratorDriver driver = CSharpGeneratorDriver.Create
            (
                generators: EnumerableExtensions.Create(generator.AsSourceGenerator())
              , optionsProvider: analyzerConfigOptionsProvider.Object
            );

            driver = driver.RunGeneratorsAndUpdateCompilation(inputCompilation, out Compilation outputCompilation, out ImmutableArray<Diagnostic> diagnostics);

            GeneratorDriverRunResult runResult = driver.GetRunResult();
            RoslynUtility.VerifyCompilation(runResult.Diagnostics);
            Assert.HasCount(1, runResult.Results);
            RoslynUtility.VerifyCompilation(runResult.Results[0]);
            IList<SyntaxTree> syntaxTrees = outputCompilation.SyntaxTrees.ToArray();
            Assert.AreEqual(inputCompilation.SyntaxTrees[0], syntaxTrees[0]);

            string[] expectedFiles =
            [
                "Microsoft.CodeAnalysis.EmbeddedAttribute.cs",
                "LazyValidationAttribute.g.cs",
                "TestConfigurationBase.g.cs",
                "TestConfigurationNested.g.cs",
                "TestConfigurationInherited.g.cs"
            ];
            for (int i = 1; i < syntaxTrees.Count; i++)
            {
                SyntaxTree outputSyntaxTree = syntaxTrees[i];
                FileInfo outputFile = new FileInfo(outputSyntaxTree.FilePath);
                string actualCode = outputSyntaxTree.ToString();
                AddTestFile(outputFile.Name, actualCode);
                Assert.AreEqual(expectedFiles[i - 1], outputFile.Name);
                string expectedCode = GetEmbeddedResourceContent(outputFile.Name).Replace("%GENERATORVERSION%", GetGeneratorVersion(typeof(EndpointGenerator)));
                AssertEqual(expectedCode, actualCode, outputName: Path.GetFileNameWithoutExtension(outputFile.Name), extension: outputFile.Extension.TrimStart('.'));
            }

            RoslynUtility.VerifyCompilation(outputCompilation);
            RoslynUtility.VerifyCompilation(diagnostics);

            Assert.HasCount(expectedFiles.Length, runResult.GeneratedTrees);
            Assert.HasCount(expectedFiles.Length, runResult.Results[0].GeneratedSources);
            Assert.HasCount(expectedFiles.Length + 1, syntaxTrees);
        }

        [TestMethod]
        public void CommandLineActionGenerator()
        {
            SyntaxTree syntaxTree = CSharpSyntaxTree.ParseText("""
                                                               using System.Collections.Generic;
                                                               using System.Threading.Tasks;
                                                               using Dibix.Sdk;
                                                               using Dibix.Sdk.Abstractions;

                                                               namespace Dibix.Generators.Tests.Tasks
                                                               {
                                                                   [CommandLineAction("dumplockfile", "Reads the given binary lock file and writes it to a human readable json file.")]
                                                                   [CommandLineActionArgument("lockFilePath", typeof(string), "Path to the binary lock file.")]
                                                                   [CommandLineActionArgument("dumpFilePath", typeof(string), "Path to the target JSON file.")]
                                                                   public sealed partial class DumpLockFileCommand
                                                                   {
                                                                       public partial Task<int> Execute(string lockFilePath, string dumpFilePath)
                                                                       {
                                                                           // Do nothing
                                                                           return Task.FromResult(0);
                                                                       }
                                                                   }

                                                                   [CommandLineAction("build", "Performs code analysis and generates artifacts from a database project.")]
                                                                   [CommandLineInputProperty("ProjectName", CommandLineInputPropertyType.String, Category = "ArtifactGeneration")]
                                                                   [CommandLineInputProperty("SqlReferencePath", CommandLineInputPropertyType.Items, Category = "Build")]
                                                                   [CommandLineInputProperty("NamingConventionPrefix", CommandLineInputPropertyType.String, Category = "SqlCodeAnalysis")]
                                                                   [CommandLineInputProperty("BaseUrl", CommandLineInputPropertyType.String, Category = "ArtifactGeneration")]
                                                                   public sealed partial class BuildCommand
                                                                   {
                                                                       public partial Task<int> Execute(BuildCommandInput input)
                                                                       {
                                                                           (string, ICollection<TaskItem>, string, string, ILogger) x = (input.ArtifactGeneration.ProjectName, input.Build.SqlReferencePath, input.SqlCodeAnalysis.NamingConventionPrefix, input.ArtifactGeneration.BaseUrl, _logger);
                                                                           return Task.FromResult(0);
                                                                       }
                                                                   }

                                                                   [CommandLineAction("sign", "Appends Dibix metadata to an existing DAC file.")]
                                                                   [CommandLineInputProperty("DacFilePath", CommandLineInputPropertyType.String)]
                                                                   [CommandLineInputProperty("IsEmbedded", CommandLineInputPropertyType.Boolean)]
                                                                   [CommandLineInputProperty("LockRetryCount", CommandLineInputPropertyType.Int32)]
                                                                   public sealed partial class SignDacFileCommand
                                                                   {
                                                                       public partial Task<int> Execute(SignDacFileCommandInput input)
                                                                       {
                                                                           (string, bool, int, System.Action<string>) x = (input.DacFilePath, input.IsEmbedded, input.LockRetryCount, _logger.LogMessage);
                                                                           return Task.FromResult(0);
                                                                       }
                                                                   }
                                                               }
                                                               """);
            Assembly systemRuntimeAssembly = AppDomain.CurrentDomain.GetAssemblies().Single(x => x.GetName().Name == "System.Runtime");
            Assembly netStandardAssembly = AppDomain.CurrentDomain.GetAssemblies().Single(x => x.GetName().Name == "netstandard");
            CSharpCompilation inputCompilation = CSharpCompilation.Create(null)
                                                                  .WithOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
                                                                  .AddReferences(MetadataReference.CreateFromFile(systemRuntimeAssembly.Location))
                                                                  .AddReferences(MetadataReference.CreateFromFile(netStandardAssembly.Location))
                                                                  .AddReference<Attribute>()
                                                                  .AddReference<Sdk.Abstractions.TaskItem>()
                                                                  .AddReference<System.CommandLine.Command>()
                                                                  .AddSyntaxTrees(syntaxTree);

            // At this state the compilation isn't valid because the generator will add the post initialization outputs that are used within this compilation
            //RoslynUtility.VerifyCompilation(inputCompilation);

            Mock<AnalyzerConfigOptionsProvider> analyzerConfigOptionsProvider = new Mock<AnalyzerConfigOptionsProvider>(MockBehavior.Strict);
            Mock<AnalyzerConfigOptions> globalAnalyzerConfigOptions = new Mock<AnalyzerConfigOptions>(MockBehavior.Strict);
            globalAnalyzerConfigOptions.Setup(x => x.TryGetValue("build_property.rootnamespace", out It.Ref<string?>.IsAny))
                                       .Returns((string _, out string? value) =>
                                       {
                                           value = typeof(GeneratorTest).Namespace;
                                           return true;
                                       });
            analyzerConfigOptionsProvider.SetupGet(x => x.GlobalOptions).Returns(globalAnalyzerConfigOptions.Object);

            IIncrementalGenerator generator = new CommandLineActionGenerator();
            GeneratorDriver driver = CSharpGeneratorDriver.Create
            (
                generators: EnumerableExtensions.Create(generator.AsSourceGenerator())
              , optionsProvider: analyzerConfigOptionsProvider.Object
            );

            driver = driver.RunGeneratorsAndUpdateCompilation(inputCompilation, out Compilation outputCompilation, out ImmutableArray<Diagnostic> diagnostics);

            GeneratorDriverRunResult runResult = driver.GetRunResult();
            RoslynUtility.VerifyCompilation(runResult.Diagnostics);
            Assert.HasCount(1, runResult.Results);
            RoslynUtility.VerifyCompilation(runResult.Results[0]);
            IList<SyntaxTree> syntaxTrees = outputCompilation.SyntaxTrees.ToArray();
            Assert.AreEqual(inputCompilation.SyntaxTrees[0], syntaxTrees[0]);

            string[] expectedFiles =
            [
                "Microsoft.CodeAnalysis.EmbeddedAttribute.cs",
                "CommandLineActionArgumentAttribute.g.cs",
                "CommandLineActionAttribute.g.cs",
                "CommandLineInputPropertyAttribute.g.cs",
                "CommandLineInputPropertyType.g.cs",
                "DibixRootCommand.g.cs",
                "DumpLockFileCommand.g.cs",
                "BuildCommand.g.cs",
                "BuildCommandInput.g.cs",
                "ArtifactGenerationInput.g.cs",
                "BuildInput.g.cs",
                "SqlCodeAnalysisInput.g.cs",
                "SignDacFileCommand.g.cs",
                "SignDacFileCommandInput.g.cs"
            ];
            for (int i = 1; i < syntaxTrees.Count; i++)
            {
                SyntaxTree outputSyntaxTree = syntaxTrees[i];
                FileInfo outputFile = new FileInfo(outputSyntaxTree.FilePath);
                string actualCode = outputSyntaxTree.ToString();
                AddTestFile(outputFile.Name, actualCode);
                Assert.AreEqual(expectedFiles[i - 1], outputFile.Name);
                string expectedCode = GetEmbeddedResourceContent(outputFile.Name).Replace("%GENERATORVERSION%", GetGeneratorVersion(typeof(EndpointGenerator)));
                AssertEqual(expectedCode, actualCode, outputName: Path.GetFileNameWithoutExtension(outputFile.Name), extension: outputFile.Extension.TrimStart('.'));
            }

            RoslynUtility.VerifyCompilation(outputCompilation);
            RoslynUtility.VerifyCompilation(diagnostics);

            Assert.HasCount(expectedFiles.Length, runResult.GeneratedTrees);
            Assert.HasCount(expectedFiles.Length, runResult.Results[0].GeneratedSources);
            Assert.HasCount(expectedFiles.Length + 1, syntaxTrees);
        }

        private static string? GetGeneratorVersion(Type generatorType)
        {
            // We could use ThisAssembly.AssemblyFileVersion here, but during development, the tests might already use a newer version than the generator compilation.
            // This happens, if a new git commit is created locally, but the generator has not been rebuilt incrementally, because it hasn't changed its source.
            return FileVersionInfo.GetVersionInfo(generatorType.Assembly.Location).FileVersion;
        }
    }
}