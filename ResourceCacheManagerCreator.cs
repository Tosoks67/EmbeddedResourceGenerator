using System.CodeDom;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Resources;
using EmbeddedResourceGenerator.BetterCSharpGenerator;
using Microsoft.CSharp;
using ResourceAssembliesFieldType =
    System.Collections.Concurrent.ConcurrentDictionary<System.Globalization.CultureInfo, System.Resources.ResourceSet>;

namespace EmbeddedResourceGenerator;

[SuppressMessage("ReSharper", "BitwiseOperatorOnEnumWithoutFlags")]
public static class ResourceCacheManagerCreator
{
    internal const string ClassName = "ResourceCacheManager";

    private const string ResourceAssembliesFieldName = "_resourceAssemblies";
    private const string ResourceLockFieldName = "_resourceLock";

    private const string InternalGetResourceSetMethod = "InternalGetResourceSet";
    private const string FallbackCulturesMethod = "FallbackCultures";
    private const string ReleaseAllResourcesMethod = nameof(ResourceManager.ReleaseAllResources);
    private const string GetResourceAssembliesMethod = "GetResourceAssemblies";

    private static readonly CodeFieldReferenceExpression ResourceAssembliesField =
        new(null, ResourceAssembliesFieldName);

    private static readonly CodeFieldReferenceExpression ResourceLockField =
        new(null, ResourceLockFieldName);

    public static void CreateAndWrite(string folder, string ns)
    {
        if (Program.LanguageVersion.Major < 2)
            throw new NotSupportedException(
                $"{Program.LanguageVersionString} is not supported as it's below C# 2.0"
            );

        using var provider = new CSharpCodeProvider();

        var unit = new CodeCompileUnit
        {
            Namespaces =
            {
                new CodeNamespace(ns)
                {
                    Imports =
                    {
                        new CodeNamespaceImport(nameof(System))
                    },
                    Types =
                    {
                        new CodeTypeDeclaration(ClassName)
                        {
                            BaseTypes =
                            {
                                new CodeTypeReference(typeof(ResourceManager))
                            },
                            Members =
                            {
                                new CodeMemberField(
                                    typeof(ResourceAssembliesFieldType),
                                    ResourceAssembliesFieldName
                                )
                                {
                                    Attributes = MemberAttributes.Private | MemberAttributes.Final
                                },
                                new CodeMemberField(
                                    typeof(object),
                                    ResourceLockFieldName
                                )
                                {
                                    Attributes = MemberAttributes.Private | MemberAttributes.Final,
                                    InitExpression = new CodeObjectCreateExpression(typeof(object))
                                },
                                GetConstructor(),
                                GetGetResourceAssembliesMethod(),
                                GetInternalGetResourceSetMethod(),
                                GetFallbackCulturesMethod(),
                                GetReleaseAllResourcesMethod()
                            }
                        }
                    }
                }
            }
        };

        using var writer = new StreamWriter(Path.Combine(folder, $"{ClassName}.Designer.cs"));

        provider.GenerateCodeFromCompileUnit(
            unit,
            writer,
            Program.GeneratorOptions
        );
    }

    private static CodeConstructor GetConstructor()
    {
        const string baseNameArgName = "baseName";
        const string assemblyArgName = "assembly";
        var baseNameArg = new CodeArgumentReferenceExpression(baseNameArgName);
        var assemblyArg = new CodeArgumentReferenceExpression(assemblyArgName);

        return new CodeConstructor
        {
            Attributes = MemberAttributes.Public,
            Parameters =
            {
                new CodeParameterDeclarationExpression(typeof(string), baseNameArgName),
                new CodeParameterDeclarationExpression(typeof(Assembly), assemblyArgName)
            },
            BaseConstructorArgs =
            {
                baseNameArg,
                assemblyArg
            },
            Statements =
            {
                new CodeAssignStatement(
                    ResourceAssembliesField,
                    new CodeObjectCreateExpression(
                        typeof(ResourceAssembliesFieldType),
                        new CodeMethodInvokeExpression(
                            null,
                            GetResourceAssembliesMethod,
                            baseNameArg,
                            assemblyArg
                        )
                    )
                )
            }
        };
    }

    private static CodeMemberMethod GetGetResourceAssembliesMethod()
    {
        const string baseNameArgName = "baseName";
        const string assemblyArgName = "assembly";
        var baseNameArg = new CodeArgumentReferenceExpression(baseNameArgName);
        var assemblyArg = new CodeArgumentReferenceExpression(assemblyArgName);

        const string prefixVarName = "prefix";
        const string invariantNameVarName = "invariantName";
        var prefixVar = new CodeVariableReferenceExpression(prefixVarName);
        var invariantNameVar = new CodeVariableReferenceExpression(invariantNameVarName);

        const string nameIterationVarName = "name";
        const string cultureIterationVarName = "culture";
        const string streamIterationVarName = "stream";
        var nameIterationVar = new CodeVariableReferenceExpression(nameIterationVarName);
        var cultureIterationVar = new CodeVariableReferenceExpression(cultureIterationVarName);
        var streamIterationVar = new CodeVariableReferenceExpression(streamIterationVarName);

        var ordinalStringComparison = new CodeFieldReferenceExpression(
            new CodeTypeReferenceExpression(typeof(StringComparison)),
            nameof(StringComparison.Ordinal)
        );

        var prefixVarLength = new CodePropertyReferenceExpression(
            prefixVar,
            nameof(string.Length)
        );

        return new CodeMemberMethod
        {
            Attributes = MemberAttributes.Private | MemberAttributes.Static,
            ReturnType = new CodeTypeReference(typeof(IEnumerable<KeyValuePair<CultureInfo, ResourceSet>>)),
            Name = GetResourceAssembliesMethod,
            Parameters =
            {
                new CodeParameterDeclarationExpression(typeof(string), baseNameArgName),
                new CodeParameterDeclarationExpression(typeof(Assembly), assemblyArgName)
            },
            Statements =
            {
                new CodeVariableDeclarationStatement(
                    typeof(string),
                    prefixVarName,
                    new CodeBinaryOperatorExpression(
                        baseNameArg,
                        CodeBinaryOperatorType.Add,
                        new CodePrimitiveExpression('.')
                    )
                ),
                new CodeVariableDeclarationStatement(
                    typeof(string),
                    invariantNameVarName,
                    new CodeBinaryOperatorExpression(
                        baseNameArg,
                        CodeBinaryOperatorType.Add,
                        new CodePrimitiveExpression(Program.ResourceSuffix)
                    )
                ),
                new CodeEnumerableIterationStatement(
                    (
                        new CodeTypeReference(typeof(string)),
                        nameIterationVarName
                    ),
                    new CodeMethodInvokeExpression(
                        assemblyArg,
                        nameof(Assembly.GetManifestResourceNames)
                    )
                )
                {
                    Statements =
                    {
                        new CodeConditionStatement(
                            new CodeNegateExpression(
                                new CodeBinaryOperatorExpression(
                                    new CodeMethodInvokeExpression(
                                        nameIterationVar,
                                        nameof(string.StartsWith),
                                        prefixVar,
                                        ordinalStringComparison
                                    ),
                                    CodeBinaryOperatorType.BooleanAnd,
                                    new CodeMethodInvokeExpression(
                                        nameIterationVar,
                                        nameof(string.EndsWith),
                                        new CodePrimitiveExpression(Program.ResourceSuffix),
                                        ordinalStringComparison
                                    )
                                )
                            ),
                            new CodeIterationContinueStatement()
                        ),
                        new CodeVariableDeclarationStatement(
                            new CodeTypeReference(typeof(CultureInfo)),
                            cultureIterationVarName
                        ),
                        new CodeTryCatchFinallyStatement(
                            [
                                new CodeAssignStatement(
                                    cultureIterationVar,
                                    new CodeTernaryExpression(
                                        new CodeBinaryOperatorExpression(
                                            nameIterationVar,
                                            CodeBinaryOperatorType.ValueEquality,
                                            invariantNameVar
                                        ),
                                        new CodePropertyReferenceExpression(
                                            new CodeTypeReferenceExpression(typeof(CultureInfo)),
                                            nameof(CultureInfo.InvariantCulture)
                                        ),
                                        new CodeMethodInvokeExpression(
                                            new CodeTypeReferenceExpression(typeof(CultureInfo)),
                                            nameof(CultureInfo.GetCultureInfo),
                                            new CodeMethodInvokeExpression(
                                                nameIterationVar,
                                                nameof(string.Substring),
                                                prefixVarLength,
                                                new CodeBinaryOperatorExpression(
                                                    new CodeBinaryOperatorExpression(
                                                        new CodePropertyReferenceExpression(
                                                            nameIterationVar,
                                                            nameof(string.Length)
                                                        ),
                                                        CodeBinaryOperatorType.Subtract,
                                                        new CodePrimitiveExpression(
                                                            Program.ResourceSuffix.Length
                                                        )
                                                    ),
                                                    CodeBinaryOperatorType.Subtract,
                                                    prefixVarLength
                                                )
                                            )
                                        )
                                    )
                                )
                            ],
                            [
                                new CodeCatchClause(
                                    string.Empty,
                                    new CodeTypeReference(typeof(CultureNotFoundException))
                                )
                                {
                                    Statements =
                                    {
                                        new CodeIterationContinueStatement()
                                    }
                                }
                            ]
                        ),
                        new CodeVariableDeclarationStatement(
                            new CodeTypeReference(typeof(Stream)),
                            streamIterationVarName,
                            new CodeMethodInvokeExpression(
                                assemblyArg,
                                nameof(Assembly.GetManifestResourceStream),
                                nameIterationVar
                            )
                        ),
                        new CodeConditionStatement(
                            new CodeBinaryOperatorExpression(
                                streamIterationVar,
                                CodeBinaryOperatorType.ValueEquality,
                                new CodePrimitiveExpression(null)
                            ),
                            new CodeIterationContinueStatement()
                        ),
                        new CodeMethodYieldReturnStatement(
                            new CodeObjectCreateExpression(
                                new CodeTypeReference(typeof(KeyValuePair<CultureInfo, ResourceSet>)),
                                cultureIterationVar,
                                new CodeObjectCreateExpression(
                                    new CodeTypeReference(typeof(ResourceSet)),
                                    streamIterationVar
                                )
                            )
                        )
                    }
                }
            }
        };
    }

    private static CodeMemberMethod GetInternalGetResourceSetMethod()
    {
        const string cultureArgName = "culture";
        const string createIfNotExistsArgName = "createIfNotExists";
        const string tryParentsArgName = "tryParents";
        var cultureArg = new CodeArgumentReferenceExpression(cultureArgName);
        var createIfNotExistsArg = new CodeArgumentReferenceExpression(createIfNotExistsArgName);
        var tryParentsArg = new CodeArgumentReferenceExpression(tryParentsArgName);

        const string culturesVarName = "cultures";
        var culturesVar = new CodeVariableReferenceExpression(culturesVarName);

        const string fallbackIterationVarName = "fallback";
        const string resourceSetIterationVarName = "resourceSet";
        var fallbackIterationVar = new CodeVariableReferenceExpression(fallbackIterationVarName);
        var resourceSetIterationVar = new CodeVariableReferenceExpression(resourceSetIterationVarName);

        return new CodeMemberMethod
        {
            Attributes = MemberAttributes.Family | MemberAttributes.Override,
            ReturnType = new CodeTypeReference(typeof(ResourceSet)),
            Name = InternalGetResourceSetMethod,
            Parameters =
            {
                new CodeParameterDeclarationExpression(typeof(CultureInfo), cultureArgName),
                new CodeParameterDeclarationExpression(typeof(bool), createIfNotExistsArgName),
                new CodeParameterDeclarationExpression(typeof(bool), tryParentsArgName)
            },
            Statements =
            {
                new CodeVariableDeclarationStatement(
                    typeof(IEnumerable<CultureInfo>),
                    culturesVarName,
                    new CodeTernaryExpression(
                        tryParentsArg,
                        new CodeMethodInvokeExpression(
                            null,
                            FallbackCulturesMethod,
                            cultureArg
                        ),
                        new CodeArrayCreateExpression(typeof(CultureInfo), [cultureArg])
                    )
                ),
                new CodeCustomBlockStatement
                {
                    Name = "lock",
                    Expression = ResourceLockField,
                    Statements =
                    {
                        new CodeEnumerableIterationStatement(
                            (new CodeTypeReference(typeof(CultureInfo)), fallbackIterationVarName),
                            culturesVar
                        )
                        {
                            Statements =
                            {
                                new CodeVariableDeclarationStatement(
                                    typeof(ResourceSet),
                                    resourceSetIterationVarName
                                ),
                                new CodeConditionStatement(
                                    new CodeMethodInvokeExpression(
                                        ResourceAssembliesField,
                                        nameof(ConcurrentDictionary<,>.TryGetValue),
                                        fallbackIterationVar,
                                        new CodeDirectionExpression(
                                            FieldDirection.Out,
                                            resourceSetIterationVar
                                        )
                                    ),
                                    new CodeMethodReturnStatement(resourceSetIterationVar)
                                )
                            }
                        }
                    }
                },
                new CodeMethodReturnStatement(
                    new CodeMethodInvokeExpression(
                        new CodeBaseReferenceExpression(),
                        InternalGetResourceSetMethod,
                        cultureArg,
                        createIfNotExistsArg,
                        tryParentsArg
                    )
                )
            }
        };
    }

    private static CodeMemberMethod GetFallbackCulturesMethod()
    {
        const string startFromArgName = "startFrom";
        var startFromArg = new CodeArgumentReferenceExpression(startFromArgName);

        const string currentCultureVarName = "currentCulture";
        var currentCultureVar = new CodeVariableReferenceExpression(currentCultureVarName);

        return new CodeMemberMethod
        {
            Attributes = MemberAttributes.Private | MemberAttributes.Static,
            ReturnType = new CodeTypeReference(typeof(IEnumerable<CultureInfo>)),
            Name = FallbackCulturesMethod,
            Parameters =
            {
                new CodeParameterDeclarationExpression(typeof(CultureInfo), startFromArgName)
            },
            Statements =
            {
                new CodeIterationStatement(
                    new CodeVariableDeclarationStatement(
                        typeof(CultureInfo),
                        currentCultureVarName,
                        startFromArg
                    ),
                    new CodeNegateExpression(
                        new CodeMethodInvokeExpression(
                            currentCultureVar,
                            nameof(Equals),
                            new CodePropertyReferenceExpression(
                                new CodeTypeReferenceExpression(typeof(CultureInfo)),
                                nameof(CultureInfo.InvariantCulture)
                            )
                        )
                    ),
                    new CodeAssignStatement(
                        currentCultureVar,
                        new CodePropertyReferenceExpression(
                            currentCultureVar,
                            nameof(CultureInfo.Parent)
                        )
                    )
                )
                {
                    Statements =
                    {
                        new CodeMethodYieldReturnStatement(currentCultureVar)
                    }
                },
                new CodeMethodYieldReturnStatement(
                    new CodePropertyReferenceExpression(
                        new CodeTypeReferenceExpression(typeof(CultureInfo)),
                        nameof(CultureInfo.InvariantCulture)
                    )
                )
            }
        };
    }

    private static CodeMemberMethod GetReleaseAllResourcesMethod()
    {
        const string resourceSetIterationVarName = "resourceSet";
        var resourceSetIterationVar = new CodeVariableReferenceExpression(resourceSetIterationVarName);

        return new CodeMemberMethod
        {
            Attributes = MemberAttributes.Public | MemberAttributes.Override,
            ReturnType = new CodeTypeReference(typeof(void)),
            Name = ReleaseAllResourcesMethod,
            Statements =
            {
                new CodeCustomBlockStatement
                {
                    Name = "lock",
                    Expression = ResourceLockField,
                    Statements =
                    {
                        new CodeEnumerableIterationStatement(
                            (new CodeTypeReference(typeof(ResourceSet)), resourceSetIterationVarName),
                            new CodePropertyReferenceExpression(
                                ResourceAssembliesField,
                                nameof(ConcurrentDictionary<,>.Values)
                            )
                        )
                        {
                            Statements =
                            {
                                new CodeMethodInvokeExpression(
                                    resourceSetIterationVar,
                                    nameof(ResourceSet.Dispose)
                                )
                            }
                        },
                        new CodeMethodInvokeExpression(
                            ResourceAssembliesField,
                            nameof(ConcurrentDictionary<,>.Clear)
                        )
                    }
                },
                new CodeMethodInvokeExpression(
                    new CodeBaseReferenceExpression(),
                    ReleaseAllResourcesMethod
                )
            }
        };
    }
}
