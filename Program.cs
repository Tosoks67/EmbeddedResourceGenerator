using System.CodeDom;
using System.CodeDom.Compiler;
using System.Globalization;
using System.Resources.Tools;
using System.Text.RegularExpressions;
using HarmonyLib;
using Microsoft.CSharp;

namespace EmbeddedResourceGenerator;

internal static class Program
{
    // todo tbh replace the whole LINQ chain in the generator with a custom enumerator to allow <3.0 to function
    internal static readonly CodeGeneratorOptions GeneratorOptions = new()
    {
        BracingStyle = "C"
    };

    internal static string ResourceSuffix { get; private set; } = ".resources";
    internal static (byte Major, byte Minor) LanguageVersion { get; private set; } = (byte.MaxValue, byte.MaxValue);
    internal static string LanguageVersionString => $"C# {LanguageVersion.Major}.{LanguageVersion.Minor}";

    private static int Main(string[] args)
    {
        const string languageVersionFlag = "--language-version";
        const string resourceSuffixFlag = "--resource-suffix";
        const string publicFlag = "--public";

        if (args.Length < 3)
        {
            Console.Error.WriteLine(
                $"""
                 Usage: {nameof(EmbeddedResourceGenerator)} <input.resx> <namespace> <project folder>

                 Optional flags (specified AFTER the required arguments):
                 {publicFlag} - if provided, generates the class as a public one, otherwise as an internal class    
                 {resourceSuffixFlag} <string> - specifies the file name suffix the resource manager
                     should search with for embedded resources
                 {languageVersionFlag} <x.y> - specifies the C# language version this generator respects.
                    All this does is remove things like the static keyword on lambdas before C# 9.0
                    but it also may throw if you tried to yield inside an iterator before C# 2.0.
                    Defaults to the latest version allowing everything
                 """
            );

            return 1;
        }

        Console.WriteLine($"Started embedding resources via {nameof(EmbeddedResourceGenerator)}");

        var harmony = new Harmony($"Tosoks67.{nameof(EmbeddedResourceGenerator)}");
        harmony.PatchAll();

        var input = args[0];
        var ns = args[1];
        var projectFolder = args[2];

        var firstNs = ns.Split('.').First();
        var isInternal = true;

        {
            if (args.Contains(publicFlag))
                isInternal = false;

            if (
                args.IndexOf(resourceSuffixFlag) is not -1
                    and var resourceSuffixIndex
                && args.Length > resourceSuffixIndex
            )
                ResourceSuffix = args[resourceSuffixIndex + 1];

            if (
                args.IndexOf(languageVersionFlag) is not -1
                    and var languageVersionIndex
                && args.Length > languageVersionIndex
                && Regex.Match(args[languageVersionIndex + 1], @"^(?<Major>\d+)\.(?<Minor>\d+)$")
                    is { Success: true } versionMatch
                && byte.TryParse(versionMatch.Groups["Major"].Value, out var major)
                && byte.TryParse(versionMatch.Groups["Minor"].Value, out var minor)
            )
                LanguageVersion = (major, minor);
        }

        var className = Path.GetFileNameWithoutExtension(input);

        using var provider = new CSharpCodeProvider();

        var originalCulture = CultureInfo.CurrentUICulture;

        string[] unmatchable;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");

            var unit = StronglyTypedResourceBuilder.Create(
                input,
                className,
                ns,
                provider,
                isInternal,
                out unmatchable
            );

            ResourceCacheManagerCreator.CreateAndWrite(projectFolder, firstNs);


            harmony.UnpatchAll(harmony.Id);

            var resourceClassTuple = unit.Namespaces
                .Cast<CodeNamespace>()
                .SelectMany(
                    static n => n.Types.Cast<CodeTypeDeclaration>(),
                    static (n, t) => (Namespace: n, Type: t)
                )
                .Single(t => t.Type.Name == className);

            resourceClassTuple.Namespace.Imports.Add(
                new CodeNamespaceImport(firstNs)
            );

            var resourceManagerProperty = resourceClassTuple.Type.Members
                .OfType<CodeMemberProperty>()
                .Single(static property => property.Name is "ResourceManager");

            var field = new CodeFieldReferenceExpression(null, "resourceMan");

            resourceManagerProperty.GetStatements.Clear();
            resourceManagerProperty.GetStatements.AddRange(
                [
                    new CodeConditionStatement(
                        new CodeMethodInvokeExpression(
                            new CodeMethodReferenceExpression(
                                new CodeTypeReferenceExpression(typeof(object)),
                                nameof(ReferenceEquals)
                            ),
                            field,
                            new CodePrimitiveExpression(null)
                        ),
                        new CodeAssignStatement(
                            field,
                            new CodeObjectCreateExpression(
                                new CodeTypeReference(ResourceCacheManagerCreator.ClassName),
                                new CodePrimitiveExpression($"{ns}.{className}"),
                                new CodePropertyReferenceExpression(
                                    new CodeTypeOfExpression(className),
                                    nameof(Type.Assembly)
                                )
                            )
                        )
                    ),
                    new CodeMethodReturnStatement(field)
                ]
            );

            using var writer = new StreamWriter(Path.ChangeExtension(input, ".Designer.cs"));

            provider.GenerateCodeFromCompileUnit(
                unit,
                writer,
                GeneratorOptions
            );
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }

        // ReSharper disable once InvertIf
        if (unmatchable.Length > 0)
        {
            Console.Error.WriteLine("Some resource names cannot be represented as identifiers:");

            foreach (var name in unmatchable)
                Console.Error.WriteLine(name);
        }

        return 0;
    }
}
