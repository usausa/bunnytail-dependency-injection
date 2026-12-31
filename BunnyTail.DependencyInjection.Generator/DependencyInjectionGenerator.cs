namespace BunnyTail.DependencyInjection.Generator;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

using BunnyTail.DependencyInjection.Generator.Models;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

using SourceGenerateHelper;

[Generator]
public sealed class DependencyInjectionGenerator : IIncrementalGenerator
{
    private const string SingletonAttributeName = "BunnyTail.DependencyInjection.SingletonAttribute";
    private const string ScopedAttributeName = "BunnyTail.DependencyInjection.ScopedAttribute";
    private const string TransientAttributeName = "BunnyTail.DependencyInjection.TransientAttribute";
    private const string InjectAttributeName = "BunnyTail.DependencyInjection.InjectAttribute";
    private const string InitializableInterfaceName = "global::BunnyTail.DependencyInjection.IInitializable";
    private const string ComponentRegistrationAttributeName = "BunnyTail.DependencyInjection.ComponentRegistrationAttribute";
    private const string FromKeyedServicesAttributeName = "Microsoft.Extensions.DependencyInjection.FromKeyedServicesAttribute";
    private const string ServiceKeyAttributeName = "Microsoft.Extensions.DependencyInjection.ServiceKeyAttribute";
    private const string ServiceCollectionExtensionsName = "Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions";
    private const string ServiceCollectionDescriptorExtensionsName = "Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions";
    private const string TrackingServiceCollectionExtensionsName = "BunnyTail.DependencyInjection.TrackingServiceCollectionExtensions";
    private const string GenerateComponentFactoryAttributeName = "BunnyTail.DependencyInjection.GenerateComponentFactoryAttribute";
    private const string ServiceCollectionName = "Microsoft.Extensions.DependencyInjection.IServiceCollection";
    private const string ServiceDescriptorName = "Microsoft.Extensions.DependencyInjection.ServiceDescriptor";
    private const string ServiceDescriptorCollectionName = "System.Collections.Generic.ICollection<Microsoft.Extensions.DependencyInjection.ServiceDescriptor>";
    private const string GeneratedServiceProviderName = "BunnyTail.DependencyInjection.GeneratedServiceProvider";
    private const string ServiceProviderScopeName = "BunnyTail.DependencyInjection.ServiceProviderScope";
    private const string TypeActivatorName = "BunnyTail.DependencyInjection.ITypeActivator";
    private const string SetsRequiredMembersAttributeName = "System.Diagnostics.CodeAnalysis.SetsRequiredMembersAttribute";
    private const string ObsoleteAttributeName = "System.ObsoleteAttribute";
    private const string ServiceLifetimeName = "Microsoft.Extensions.DependencyInjection.ServiceLifetime";
    private const string ForwardingServiceDescriptorName = "BunnyTail.DependencyInjection.Internal.ForwardingServiceDescriptor";

    private const string GeneratedComponentsHintName = "GeneratedComponents.g.cs";

    private const string IgnoreInterfaceProperty = "_DependencyInjectionIgnoreInterface";

    private const string ServiceCollectionExtensionsReference = "global::" + ServiceCollectionExtensionsName;
    private const string TrackingServiceCollectionExtensionsReference = "global::" + TrackingServiceCollectionExtensionsName;
    private const string ForwardingServiceDescriptorReference = "global::" + ForwardingServiceDescriptorName;
    private const string ServiceLifetimeReference = "global::" + ServiceLifetimeName;
    private const string ServiceResolverReference = "global::BunnyTail.DependencyInjection.Internal.ServiceResolver";

    private const string FactoryWarnings = "CS0612, CS0618, CS8631, CS8634, CS8714";

    private static readonly SymbolDisplayFormat KeyFormat =
        SymbolDisplayFormat.FullyQualifiedFormat.AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.ExpandValueTuple);

    // ------------------------------------------------------------
    // Initialize
    // ------------------------------------------------------------

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var ignoreInterfacesProvider = context.AnalyzerConfigOptionsProvider
            .Select(static (provider, _) => SelectIgnoreInterfaces(provider));

        // Attribute: [Singleton] / [Scoped] / [Transient]
        var singletonProvider = CreateComponentProvider(context, SingletonAttributeName, "Singleton");
        var scopedProvider = CreateComponentProvider(context, ScopedAttributeName, "Scoped");
        var transientProvider = CreateComponentProvider(context, TransientAttributeName, "Transient");

        // Add* / TryAdd*
        var collectedProvider = context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, _) => IsAddInvocationSyntax(node),
                static (ctx, _) => CreateCollectedModel(ctx))
            .Where(static x => x is not null)
            .Select(static (x, _) => x!);

        // [ComponentRegistration]
        var methodProvider = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                ComponentRegistrationAttributeName,
                static (node, _) => node is MethodDeclarationSyntax,
                static (ctx, _) => CreateMethodModel(ctx))
            .Collect();

        // Convention match: In this assembly
        var candidateProvider = methodProvider
            .Combine(context.CompilationProvider)
            .Select(static (source, token) => CollectCandidates(source.Left, source.Right, token))
            .WithTrackingName("Candidates");

        // Open generic definition
        var openGenericProvider = context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, _) => IsOpenGenericInvocationSyntax(node),
                static (ctx, _) => CreateOpenGenericModel(ctx))
            .Where(static x => x is not null)
            .Select(static (x, _) => x!);

        // [GenerateComponentFactory]
        var generateComponentFactoryProvider = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                GenerateComponentFactoryAttributeName,
                static (_, _) => true,
                static (ctx, _) => CreateGenerateComponentFactoryModels(ctx))
            .SelectMany(static (models, _) => models);

        // Closed generic usages
        var genericUsageProvider = context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, _) => IsGenericUsageSyntax(node),
                static (ctx, _) => CreateGenericUsageModel(ctx.Node))
            .Where(static x => x is not null)
            .Select(static (x, _) => x!);

        // This assembly name
        var assemblyNameProvider = context.CompilationProvider
            .Select(static (compilation, _) => compilation.AssemblyName ?? "Generated");

        // Referenced assemblies
        var referenceProvider = context.MetadataReferencesProvider
            .Collect()
            .Combine(context.CompilationProvider.Select(static (compilation, _) => new CompilationKeyModel(compilation.AssemblyName, compilation.Options)))
            .Select(static (source, _) => CreateReferenceCompilation(source.Left, source.Right));

        // [ComponentModule] referenced assemblies
        var referencedModulesProvider = referenceProvider
            .Select(static (compilation, token) => CollectReferencedModules(compilation, token))
            .WithTrackingName("ReferencedModules");

        // Closed generic factories
        var closedFactoriesProvider = openGenericProvider.Collect()
            .Combine(genericUsageProvider.Collect())
            .Combine(context.CompilationProvider)
            .Select(static (source, token) => DiscoverClosedGenericFactories(source.Left.Left, source.Left.Right, source.Right, token));

        // External scan
        var externalCandidatesProvider = methodProvider
            .Select(static (methods, _) => CollectExternalRequests(methods))
            .Combine(referenceProvider)
            .Select(static (source, token) => CollectExternalCandidates(source.Left, source.Right, token))
            .WithTrackingName("ExternalCandidates");

        var registrationProvider = singletonProvider.Collect()
            .Combine(scopedProvider.Collect())
            .Combine(transientProvider.Collect())
            .Combine(collectedProvider.Collect());
        var conventionProvider = methodProvider
            .Combine(candidateProvider)
            .Combine(externalCandidatesProvider);
        var factoryProvider = generateComponentFactoryProvider.Collect()
            .Combine(closedFactoriesProvider);
        var projectProvider = assemblyNameProvider
            .Combine(referencedModulesProvider)
            .Combine(ignoreInterfacesProvider);

        var resultProvider = registrationProvider
            .Combine(conventionProvider)
            .Combine(factoryProvider.Combine(projectProvider))
            .Select(static (source, _) => Analyze(new GenerationInput(
                source.Left.Left.Left.Left.Left,
                source.Left.Left.Left.Left.Right,
                source.Left.Left.Left.Right,
                source.Left.Left.Right,
                source.Left.Right.Left.Left,
                source.Left.Right.Left.Right,
                source.Right.Left.Left,
                source.Left.Right.Right,
                source.Right.Left.Right,
                source.Right.Right.Left.Left,
                source.Right.Right.Left.Right,
                source.Right.Right.Right)));

        context.ReportDiagnostics(resultProvider.SelectMany(static (result, _) => result.Diagnostics.Distinct()));
        context.RegisterSourceOutput(resultProvider.Select(static (result, _) => result.Value), static (context, model) => Execute(context, model));
    }

    private static string ToNamespace(string assemblyName) =>
        String.Join(".", assemblyName.Split('.').Select(static part =>
        {
            var buffer = new StringBuilder(part.Length + 1);
            foreach (var c in part)
            {
                buffer.Append(SyntaxFacts.IsIdentifierPartCharacter(c) ? c : '_');
            }

            if ((buffer.Length == 0) || !SyntaxFacts.IsIdentifierStartCharacter(buffer[0]))
            {
                buffer.Insert(0, '_');
            }

            return buffer.ToString();
        }));

    // ------------------------------------------------------------
    // Parser
    // ------------------------------------------------------------

    private static EquatableArray<string> SelectIgnoreInterfaces(AnalyzerConfigOptionsProvider provider)
    {
        if (provider.GlobalOptions.GetBase64BuildProperty(IgnoreInterfaceProperty) is not { Length: > 0 } value)
        {
            return [];
        }

        var names = value.Split(',', ';')
            .Select(static x => x.Trim())
            .Where(static x => x.Length > 0)
            .ToArray();
        return [with(names)];
    }

    private static IncrementalValuesProvider<Result<ComponentTargetModel>> CreateComponentProvider(IncrementalGeneratorInitializationContext context, string attributeName, string lifetime) =>
        context.SyntaxProvider
            .ForAttributeWithMetadataName(
                attributeName,
                static (syntax, _) => syntax is ClassDeclarationSyntax or RecordDeclarationSyntax,
                (ctx, _) => CreateComponentModels(ctx, lifetime))
            .SelectMany(static (models, _) => models);

    private static string ToKey(ITypeSymbol type) =>
        type.ToDisplayString(KeyFormat);

    private static string ToName(ITypeSymbol type) =>
        type.ToDisplayString(SymbolDisplayFormats.FullyQualifiedNullable);

    private static bool IsObsoleteError(ISymbol symbol) =>
        symbol.IsObsolete(out var isError) && isError;

    private static bool IsObsoleteErrorClass(INamedTypeSymbol symbol) =>
        CanBeObsoleteClass(symbol, isError: true) && IsObsoleteError(symbol);

    private static bool IsObsoleteErrorSetter(IPropertySymbol property, IMethodSymbol setter)
    {
        var canBeObsolete = property.HasAttribute(ObsoleteAttributeName);
        for (var current = property; !canBeObsolete && (current is not null); current = current.OverriddenProperty)
        {
            canBeObsolete = CanHaveAttribute(current, static x => HasObsoleteAttribute(x, isError: true));
        }

        return canBeObsolete && IsObsoleteError(setter);
    }

    private static bool IsObsoleteErrorMethod(IMethodSymbol method)
    {
        var canBeObsolete = method.HasAttribute(ObsoleteAttributeName);
        for (var current = method.OverriddenMethod; !canBeObsolete && (current is not null); current = current.OverriddenMethod)
        {
            canBeObsolete = CanHaveAttribute(current, static x => HasObsoleteAttribute(x.AttributeLists, isError: true));
        }

        return canBeObsolete && IsObsoleteError(method);
    }

    private static bool CanHaveAttribute(ISymbol member, Func<MemberDeclarationSyntax, bool> predicate)
    {
        foreach (var reference in member.DeclaringSyntaxReferences)
        {
            if ((reference.GetSyntax() is MemberDeclarationSyntax declaration) && !declaration.Modifiers.Any(SyntaxKind.PartialKeyword) && !predicate(declaration))
            {
                return false;
            }
        }

        return true;
    }

    private static bool CanBeObsoleteClass(INamedTypeSymbol symbol, bool isError) =>
        symbol.HasAttribute(ObsoleteAttributeName) ||
        ((symbol.ContainingType is { } containingType) && CanBeObsolete(containingType, isError));

    private static bool CanBeObsolete(INamedTypeSymbol symbol, bool isError)
    {
        for (var type = symbol; type is not null; type = type.ContainingType)
        {
            var references = type.DeclaringSyntaxReferences;
            if (references.IsEmpty)
            {
                return type.IsObsolete();
            }

            foreach (var reference in references)
            {
                if ((reference.GetSyntax() is MemberDeclarationSyntax declaration) && HasObsoleteAttribute(declaration.AttributeLists, isError))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasObsoleteAttribute(MemberDeclarationSyntax declaration, bool isError)
    {
        if (HasObsoleteAttribute(declaration.AttributeLists, isError))
        {
            return true;
        }

        if (declaration is PropertyDeclarationSyntax { AccessorList: { } accessorList })
        {
            foreach (var accessor in accessorList.Accessors)
            {
                if (HasObsoleteAttribute(accessor.AttributeLists, isError))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasObsoleteAttribute(SyntaxList<AttributeListSyntax> attributeLists, bool isError)
    {
        foreach (var attributeList in attributeLists)
        {
            foreach (var attribute in attributeList.Attributes)
            {
                if ((SelectSimpleName(attribute.Name) is "Obsolete" or "ObsoleteAttribute") && (!isError || CanBeError(attribute)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string? SelectSimpleName(NameSyntax name) =>
        name switch
        {
            QualifiedNameSyntax qualifiedName => qualifiedName.Right.Identifier.ValueText,
            AliasQualifiedNameSyntax aliasQualifiedName => aliasQualifiedName.Name.Identifier.ValueText,
            SimpleNameSyntax simpleName => simpleName.Identifier.ValueText,
            _ => null
        };

    private static bool CanBeError(AttributeSyntax attribute) =>
        attribute.ArgumentList?.Arguments.Count(static x => (x.NameEquals is null) && !x.Expression.IsKind(SyntaxKind.FalseLiteralExpression)) > 1;

    private static bool IsReferable(INamedTypeSymbol symbol, Compilation compilation) =>
        ((symbol.ContainingType is not { } containing) || !ContainsTypeParameter(containing)) &&
        symbol.CanBeNamedWithin(compilation.Assembly, compilation);

    private static bool ContainsMissingType(ITypeSymbol type) =>
        type.ContainsType(static x => x.TypeKind == TypeKind.Error);

    private static bool ContainsUnresolvedName(ITypeSymbol type) =>
        type.ContainsType(static x => (x.TypeKind == TypeKind.Error) && IsNamespaceUnknown(x));

    private static bool IsNamespaceUnknown(ITypeSymbol type) =>
        type.ContainingNamespace is null or { IsGlobalNamespace: true };

    private static NameScopeModel CreateNameScope(INamedTypeSymbol symbol, EquatableArray<UsingInfo> usings) =>
        new(
            symbol.ContainingNamespace.IsGlobalNamespace ? null : symbol.ContainingNamespace.ToDisplayString(),
            JoinTypeNames(symbol),
            usings);

    private static string JoinTypeNames(INamedTypeSymbol symbol) =>
        symbol.ContainingType is null ? symbol.Name : JoinTypeNames(symbol.ContainingType) + "_" + symbol.Name;

    private static EquatableArray<UsingInfo>? SelectUsings(SyntaxNode node, Compilation compilation) =>
        !HasExternAlias(node) ? new EquatableArray<UsingInfo>(compilation.GetSemanticModel(node.SyntaxTree).GetUsings(node)) : (EquatableArray<UsingInfo>?)null;

    private static bool HasExternAlias(SyntaxNode node)
    {
        for (var current = node.Parent; current is not null; current = current.Parent)
        {
            if (current is CompilationUnitSyntax { Externs.Count: > 0 } or BaseNamespaceDeclarationSyntax { Externs.Count: > 0 })
            {
                return true;
            }
        }

        return false;
    }

    private static NameScopeModel? SelectServiceScope(INamedTypeSymbol symbol, ITypeSymbol serviceType, AttributeData attribute, Compilation compilation) =>
        ContainsUnresolvedName(serviceType) &&
        (attribute.ApplicationSyntaxReference is { } reference) &&
        (SelectUsings(reference.GetSyntax(), compilation) is { } usings)
            ? CreateNameScope(symbol, usings)
            : null;

    private static bool HasPartialContainingType(INamedTypeSymbol symbol)
    {
        for (var type = symbol.ContainingType; type is not null; type = type.ContainingType)
        {
            if (IsPartial(type))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsPartial(INamedTypeSymbol symbol)
    {
        foreach (var reference in symbol.DeclaringSyntaxReferences)
        {
            if ((reference.GetSyntax() is TypeDeclarationSyntax declaration) && declaration.Modifiers.Any(SyntaxKind.PartialKeyword))
            {
                return true;
            }
        }

        return false;
    }

    private static Regex? CreateRegex(string pattern)
    {
        try
        {
            return new Regex(pattern);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // ------------------------------------------------------------
    // Parser : shared factory analysis
    // ------------------------------------------------------------

    private static FactoryModel CreateFactoryModel(INamedTypeSymbol symbol, Compilation compilation)
    {
        var implementationType = ToKey(symbol);

        // コンストラクタ選択: MEDI 規則の前提 = 最大パラメータの public コンストラクタ
        // Constructor selection: assumes MEDI rules = the public constructor with the most parameters.
        var constructors = symbol.InstanceConstructors
            .Where(static x => x.DeclaredAccessibility == Accessibility.Public)
            .OrderByDescending(static x => x.Parameters.Length)
            .ToArray();
        var constructor = constructors.Length > 0 ? constructors[0] : null;

        // 同数の最大コンストラクタが複数あり、互いに superset でない場合は曖昧 (BTDI0201)
        // Ambiguous when multiple constructors share the maximum parameter count and are not supersets of each other (BTDI0201).
        var ambiguous = false;
        if ((constructors.Length > 1) && (constructors[0].Parameters.Length == constructors[1].Parameters.Length))
        {
            var first = new HashSet<string>(constructors[0].Parameters.Select(static x => ToKey(x.Type)));
            var second = new HashSet<string>(constructors[1].Parameters.Select(static x => ToKey(x.Type)));
            ambiguous = !first.SetEquals(second);
        }

        var eligibleUnkeyed = (constructor is not null) && !ambiguous && !IsObsoleteError(constructor) && !IsConstructorExpected(symbol, constructor, compilation);
        var eligibleKeyed = eligibleUnkeyed;
        List<ISymbol>? missingMembers = null;
        var parameters = new ParameterModel[constructor is not null ? constructor.Parameters.Length : 0];
        if (constructor is not null)
        {
            for (var i = 0; i < constructor.Parameters.Length; i++)
            {
                var parameter = constructor.Parameters[i];
                var (key, name, kind, keyLiteral, inCompilation, isValueType) = CreateDependencyModel(parameter.Type, parameter.GetAttributes(), compilation);
                if (ContainsMissingType(parameter.Type))
                {
                    (missingMembers ??= []).Add(parameter);
                    inCompilation = false;
                }

                parameters[i] = new ParameterModel(key, name, SelectTypeOfExpression(parameter.Type), inCompilation, isValueType, parameter.HasExplicitDefaultValue, kind, keyLiteral);

                // 既定値付き引数は生成ファクトリ不可 (GetRequiredService と挙動が変わるため互換経路へ)
                // Parameters with default values disqualify the generated factory (behavior differs from GetRequiredService; runtime path is used).
                if (parameter.HasExplicitDefaultValue)
                {
                    eligibleUnkeyed = false;
                    eligibleKeyed = false;
                }

                if ((kind == DependencyKinds.KeyedExplicit) && (keyLiteral is null))
                {
                    eligibleUnkeyed = false;
                    eligibleKeyed = false;
                }

                // 解決中のキーを必要とする依存 ([ServiceKey] / キー省略の [FromKeyedServices]) は keyed ファクトリでのみ扱える。
                // リテラルキーの [FromKeyedServices(key)] は key を参照しないので非 keyed ファクトリからも出力できる
                // Dependencies that need the key being resolved ([ServiceKey], [FromKeyedServices] without a key) can only
                // be handled by a keyed factory. A literal [FromKeyedServices(key)] never references key, so an unkeyed
                // factory can emit it too.
                if (kind is DependencyKinds.ServiceKey or DependencyKinds.KeyedInherit)
                {
                    eligibleUnkeyed = false;
                }
            }
        }

        // [Inject] プロパティの収集
        // Collect [Inject] properties.
        var injectProperties = new List<PropertyModel>();
        List<string>? invalidInjectProperties = null;
        List<ReflectedMemberModel>? reflectedMembers = null;
        foreach (var (property, inject) in GetInjectProperties(symbol))
        {
            var setter = property.GetOwnOrInheritedSetMethod();
            if ((setter is null) || (setter.DeclaredAccessibility != Accessibility.Public))
            {
                AddReflectedMembers(reflectedMembers ??= [], property);
                (invalidInjectProperties ??= []).Add(property.Name);
                eligibleUnkeyed = false;
                eligibleKeyed = false;
                continue;
            }

            if (!IsDeclaredByImplementation(property, symbol, implementationType, compilation))
            {
                AddReflectedMembers(reflectedMembers ??= [], property);
            }

            if (IsObsoleteErrorSetter(property, setter))
            {
                eligibleUnkeyed = false;
                eligibleKeyed = false;
            }

            var (key, name, kind, keyLiteral, inCompilation, isValueType) = CreateDependencyModel(property.Type, [], compilation);
            if (ContainsMissingType(property.Type))
            {
                (missingMembers ??= []).Add(property);
                inCompilation = false;
            }

            // MEDI の [FromKeyedServices] / [ServiceKey] は Parameter 限定でプロパティには付けられないため、
            // キーは [Inject(Key = ...)] から読む。リテラルキーは解決中のキーを必要としないので適格は落とさない
            // MEDI's [FromKeyedServices] / [ServiceKey] are parameter only, so the key is read from [Inject(Key = ...)].
            // A literal key needs no resolving key, so neither eligibility flag drops.
            if (SelectInjectKey(inject) is { } injectKey)
            {
                kind = DependencyKinds.KeyedExplicit;
                keyLiteral = SelectKeyLiteral(injectKey, compilation);
                if (keyLiteral is null)
                {
                    eligibleUnkeyed = false;
                    eligibleKeyed = false;
                }
            }

            injectProperties.Add(new PropertyModel(property.Name, key, name, SelectTypeOfExpression(property.Type), inCompilation, isValueType, kind, keyLiteral));
        }

        if ((constructor is not null) &&
            !constructor.HasAttribute(SetsRequiredMembersAttributeName) &&
            HasRequiredMemberOtherThan(symbol, injectProperties))
        {
            eligibleUnkeyed = false;
            eligibleKeyed = false;
        }

        // IDisposable / IAsyncDisposable 実装型は disposal 追跡が必要なためインライン展開不可
        // Types implementing IDisposable / IAsyncDisposable need disposal tracking and cannot be inlined.
        var disposable = false;
        var initializableInterface = false;
        foreach (var interfaceType in symbol.AllInterfaces)
        {
            var interfaceName = ToKey(interfaceType);
            if ((interfaceType.SpecialType == SpecialType.System_IDisposable) || (interfaceName == "global::System.IAsyncDisposable"))
            {
                disposable = true;
            }
            else if (interfaceName == InitializableInterfaceName)
            {
                initializableInterface = true;
            }
        }

        // 初期化コールバック: ライフタイム属性の PostConstruct 指定を収集する (相違があれば BTDI0203)
        // Initialization callback: collect PostConstruct from lifetime attributes (BTDI0203 when they disagree).
        var postConstruct = SelectPostConstruct(symbol, out var conflictingPostConstruct);
        var postConstructMethod = postConstruct is not null ? FindPostConstructMethod(symbol, postConstruct) : null;
        if (postConstructMethod is not null)
        {
            if (!IsDeclaredByImplementation(postConstructMethod, symbol, implementationType, compilation))
            {
                (reflectedMembers ??= []).Add(CreateReflectedMember(postConstructMethod));
            }

            if (IsObsoleteErrorMethod(postConstructMethod))
            {
                eligibleUnkeyed = false;
                eligibleKeyed = false;
            }
        }

        NameScopeModel? scope = null;
        if ((eligibleUnkeyed || eligibleKeyed) &&
            ((missingMembers is not null) || symbol.IsGenericType) &&
            !TrySelectFactoryScope(symbol, missingMembers, compilation, out scope))
        {
            eligibleUnkeyed = false;
            eligibleKeyed = false;
        }

        return new FactoryModel(
            implementationType,
            ToName(symbol),
            constructor is not null,
            eligibleUnkeyed,
            eligibleKeyed,
            ambiguous,
            disposable,
            postConstruct,
            initializableInterface,
            (postConstruct is not null) && (postConstructMethod is null),
            conflictingPostConstruct,
            new EquatableArray<ParameterModel>(parameters),
            new EquatableArray<PropertyModel>(injectProperties),
            invalidInjectProperties is null ? [] : new EquatableArray<string>(invalidInjectProperties),
            reflectedMembers is null ? [] : new EquatableArray<ReflectedMemberModel>(reflectedMembers),
            scope);
    }

    private static bool IsConstructorExpected(INamedTypeSymbol symbol, IMethodSymbol constructor, Compilation compilation)
    {
        if (!constructor.IsImplicitlyDeclared || !IsPartial(symbol))
        {
            return false;
        }

        foreach (var member in symbol.GetMembers())
        {
            if (IsAssignedInConstructor(member))
            {
                return true;
            }
        }

        if (symbol.BaseType is not { TypeKind: TypeKind.Class, SpecialType: SpecialType.None } baseType)
        {
            return false;
        }

        foreach (var baseConstructor in baseType.InstanceConstructors)
        {
            if (baseConstructor.Parameters.All(static x => x.IsOptional || x.IsParams) && compilation.IsSymbolAccessibleWithin(baseConstructor, symbol))
            {
                return IsConstructorExpected(baseType, baseConstructor, compilation);
            }
        }

        return true;
    }

    private static bool IsAssignedInConstructor(ISymbol member) =>
        member switch
        {
            IFieldSymbol { IsStatic: false, IsReadOnly: true, IsImplicitlyDeclared: false } field =>
                field.DeclaringSyntaxReferences[0].GetSyntax() is VariableDeclaratorSyntax { Initializer: null },
            IPropertySymbol { IsStatic: false, IsReadOnly: true, IsAbstract: false, IsImplicitlyDeclared: false } property =>
                (property.DeclaringSyntaxReferences[0].GetSyntax() is PropertyDeclarationSyntax { Initializer: null, AccessorList: { } accessorList } declaration) &&
                !declaration.Modifiers.Any(SyntaxKind.PartialKeyword) &&
                accessorList.Accessors.All(static x => (x.Body is null) && (x.ExpressionBody is null)),
            _ => false
        };

    private static IEnumerable<(IPropertySymbol Property, AttributeData Attribute)> GetInjectProperties(INamedTypeSymbol symbol)
    {
        for (var type = symbol; type is { SpecialType: not SpecialType.System_Object }; type = type.BaseType)
        {
            foreach (var member in type.GetMembers())
            {
                if ((member is IPropertySymbol { DeclaredAccessibility: Accessibility.Public, IsIndexer: false, IsStatic: false } property) &&
                    !IsHidden(property, symbol) &&
                    (FindInjectAttribute(property) is { } attribute))
                {
                    yield return (property, attribute);
                }
            }
        }
    }

    private static bool IsHidden(IPropertySymbol property, INamedTypeSymbol symbol)
    {
        for (var type = symbol; !SymbolEqualityComparer.Default.Equals(type, property.ContainingType); type = type.BaseType!)
        {
            if (type.GetMembers(property.Name).Any(static x => x.DeclaredAccessibility == Accessibility.Public))
            {
                return true;
            }
        }

        return false;
    }

    private static AttributeData? FindInjectAttribute(IPropertySymbol property)
    {
        var attribute = property.FindAttribute(InjectAttributeName);
        for (var current = property.OverriddenProperty; (attribute is null) && (current is not null); current = current.OverriddenProperty)
        {
            if (CanHaveAttribute(current, static x => HasInjectAttribute(x.AttributeLists)))
            {
                attribute = current.FindAttribute(InjectAttributeName);
            }
        }

        return attribute;
    }

    private static bool HasInjectAttribute(SyntaxList<AttributeListSyntax> attributeLists)
    {
        foreach (var attributeList in attributeLists)
        {
            foreach (var attribute in attributeList.Attributes)
            {
                if (SelectSimpleName(attribute.Name) is "Inject" or "InjectAttribute")
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsDeclaredByImplementation(ISymbol member, INamedTypeSymbol symbol, string implementationType, Compilation compilation) =>
        !member.IsOverride &&
        SymbolEqualityComparer.Default.Equals(member.ContainingType, symbol) &&
        SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, compilation.Assembly) &&
        (implementationType.IndexOf('<') < 0) &&
        (implementationType.IndexOf('@') < 0);

    private static void AddReflectedMembers(List<ReflectedMemberModel> members, IPropertySymbol property)
    {
        for (var declared = property; declared is not null; declared = declared.OverriddenProperty)
        {
            members.Add(new ReflectedMemberModel(declared.Name, ToSignature(declared.ContainingType), declared.ContainingAssembly.Name));
        }
    }

    private static ReflectedMemberModel CreateReflectedMember(IMethodSymbol method) =>
        new(method.Name + "()", ToSignature(method.ContainingType), method.ContainingAssembly.Name);

    private static string ToSignature(INamespaceOrTypeSymbol symbol)
    {
        var container = (INamespaceOrTypeSymbol)symbol.ContainingType ?? symbol.ContainingNamespace;
        return container is INamespaceSymbol { IsGlobalNamespace: true }
            ? symbol.MetadataName
            : ToSignature(container) + "." + symbol.MetadataName;
    }

    private static bool HasRequiredMemberOtherThan(INamedTypeSymbol symbol, List<PropertyModel> injectProperties)
    {
        for (var type = symbol; type is { SpecialType: not SpecialType.System_Object }; type = type.BaseType)
        {
            foreach (var member in type.GetMembers())
            {
                if (member is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true })
                {
                    var name = member.Name;
                    if (injectProperties.All(x => x.Name != name))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static string? SelectPostConstruct(INamedTypeSymbol symbol, out bool conflicting)
    {
        string? postConstruct = null;
        conflicting = false;
        foreach (var attribute in symbol.GetAttributes())
        {
            foreach (var argument in attribute.NamedArguments)
            {
                if ((argument.Key == "PostConstruct") && (argument.Value.Value is string value) && IsLifetimeAttribute(attribute.AttributeClass))
                {
                    if (postConstruct is null)
                    {
                        postConstruct = value;
                    }
                    else if (postConstruct != value)
                    {
                        conflicting = true;
                    }
                }
            }
        }

        return postConstruct;
    }

    private static bool IsLifetimeAttribute(INamedTypeSymbol? symbol) =>
        symbol.HasFullyQualifiedMetadataName(SingletonAttributeName) ||
        symbol.HasFullyQualifiedMetadataName(ScopedAttributeName) ||
        symbol.HasFullyQualifiedMetadataName(TransientAttributeName);

    // TODO
    private static IMethodSymbol? FindPostConstructMethod(INamedTypeSymbol symbol, string name)
    {
        for (var type = symbol; type is not null; type = type.BaseType)
        {
            foreach (var member in type.GetMembers(name))
            {
                if (member is IMethodSymbol { IsStatic: false, Parameters.Length: 0, ReturnsVoid: true, IsGenericMethod: false, DeclaredAccessibility: Accessibility.Public, MethodKind: MethodKind.Ordinary } method)
                {
                    return method;
                }
            }
        }

        return null;
    }

    private static bool TrySelectFactoryScope(INamedTypeSymbol symbol, List<ISymbol>? missingMembers, Compilation compilation, out NameScopeModel? scope)
    {
        scope = null;
        if (symbol.IsGenericType && ContainsUnresolvedName(symbol))
        {
            return false;
        }

        if (missingMembers is null)
        {
            return true;
        }

        SyntaxNode? declaration = null;
        EquatableArray<UsingInfo>? usings = null;
        foreach (var member in missingMembers)
        {
            var references = member.DeclaringSyntaxReferences;
            if (references.IsEmpty)
            {
                return false;
            }

            if (!ContainsUnresolvedName(member is IParameterSymbol parameter ? parameter.Type : ((IPropertySymbol)member).Type))
            {
                continue;
            }

            if (!CanCopyScope(member.ContainingType, symbol))
            {
                return false;
            }

            var current = references[0].GetSyntax().FirstAncestorOrSelf<TypeDeclarationSyntax>()!;
            if (ReferenceEquals(current, declaration))
            {
                continue;
            }

            var currentUsings = SelectUsings(current, compilation);
            if ((currentUsings is null) || ((usings is not null) && !new HashSet<UsingInfo>(usings).SetEquals(currentUsings)))
            {
                return false;
            }

            declaration = current;
            usings = currentUsings;
        }

        if (usings is not null)
        {
            scope = CreateNameScope(symbol, usings.Value);
        }

        return true;
    }

    private static bool CanCopyScope(INamedTypeSymbol type, INamedTypeSymbol symbol) =>
        SymbolEqualityComparer.Default.Equals(type.ContainingNamespace, symbol.ContainingNamespace) &&
        !HasPartialContainingType(type) &&
        (!type.IsGenericType || !ContainsUnresolvedName(type));

    // TODO
    private static (string Key, string Name, int Kind, string? KeyLiteral, bool InCompilation, bool IsValueType) CreateDependencyModel(ITypeSymbol type, ImmutableArray<AttributeData> attributes, Compilation compilation)
    {
        var key = ToKey(type);
        var name = ToName(type.IsReferenceType ? type.WithNullableAnnotation(NullableAnnotation.NotAnnotated) : type);
        var inCompilation = SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly);
        var isValueType = type.IsValueType;

        foreach (var attribute in attributes)
        {
            var attributeName = attribute.AttributeClass?.ToDisplayString();
            if (attributeName == ServiceKeyAttributeName)
            {
                return (key, name, DependencyKinds.ServiceKey, null, inCompilation, isValueType);
            }

            if (attributeName == FromKeyedServicesAttributeName)
            {
                if (attribute.AttributeConstructor is null)
                {
                    return (key, name, DependencyKinds.KeyedExplicit, null, inCompilation, isValueType);
                }

                if (attribute.ConstructorArguments.Length == 0)
                {
                    return (key, name, DependencyKinds.KeyedInherit, null, inCompilation, isValueType);
                }

                var argument = attribute.ConstructorArguments[0];
                if (IsNullKey(argument))
                {
                    // [FromKeyedServices(null)] = 非 keyed 解決 / resolves non-keyed
                    return (key, name, DependencyKinds.Service, null, inCompilation, isValueType);
                }

                return (key, name, DependencyKinds.KeyedExplicit, SelectKeyLiteral(argument, compilation), inCompilation, isValueType);
            }
        }

        return (key, name, DependencyKinds.Service, null, inCompilation, isValueType);
    }

    private static bool IsNullKey(TypedConstant key) =>
        key.IsNull && (key.Kind != TypedConstantKind.Error);

    private static string? SelectKeyLiteral(TypedConstant key, Compilation compilation)
    {
        var type = key.Kind switch
        {
            TypedConstantKind.Enum => key.Type,
            TypedConstantKind.Type => key.Value as ITypeSymbol,
            _ => null
        };
        return (type is null) || type.CanBeNamedWithin(compilation.Assembly, compilation) ? key.ToCSharpExpression() : null;
    }

    private static string? SelectTypeOfExpression(ITypeSymbol type)
    {
        if (type.TypeKind == TypeKind.Dynamic)
        {
            return "typeof(object)";
        }

        return (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable) && (nullable.TypeArguments[0].TypeKind == TypeKind.Error)
            ? type.ToTypeOfExpression()
            : null;
    }

    // [Inject(Key = ...)] のキーリテラルを取り出す (未指定または null なら非 keyed 解決)
    // Extracts the key literal of [Inject(Key = ...)] (unspecified or null resolves non-keyed).
    private static TypedConstant? SelectInjectKey(AttributeData attribute)
    {
        foreach (var argument in attribute.NamedArguments)
        {
            if ((argument.Key == "Key") && !IsNullKey(argument.Value))
            {
                return argument.Value;
            }
        }

        return null;
    }

    // TODO
    private static EquatableArray<TypeNameModel> CollectInterfaces(INamedTypeSymbol symbol, Compilation compilation, bool isReferenced, out NameScopeModel? scope)
    {
        scope = null;
        var declaredInterfaces = GetDeclaredInterfaces(symbol, isReferenced);
        if (declaredInterfaces.IsEmpty)
        {
            return [];
        }

        var allowsObsolete = CanBeObsoleteClass(symbol, isError: false);
        var assembly = isReferenced ? symbol.ContainingAssembly : null;
        var interfaces = new TypeNameModel[declaredInterfaces.Length];
        var count = 0;
        var isUnresolved = false;
        foreach (var type in declaredInterfaces)
        {
            if (type.SpecialType == SpecialType.System_IDisposable)
            {
                continue;
            }

            var name = ToName(type);
            if (name is not ("global::System.IAsyncDisposable" or InitializableInterfaceName))
            {
                var traits = GetTypeTraits(type, allowsObsolete, assembly);
                isUnresolved |= (traits & TypeTraits.UnresolvedName) != 0;
                interfaces[count] = new TypeNameModel(
                    SelectKey(type, name, traits),
                    name,
                    ((traits & TypeTraits.Unverified) == 0) || (((traits & TypeTraits.ObsoleteError) == 0) && type.CanBeNamedWithin(compilation.Assembly, compilation)),
                    (type.TypeKind == TypeKind.Error) && SymbolEqualityComparer.Default.Equals(type, symbol.BaseType));
                count++;
            }
        }

        if (isUnresolved && !isReferenced)
        {
            scope = SelectInterfaceScope(symbol, compilation);
        }

        Array.Resize(ref interfaces, count);
        return [with(interfaces)];
    }

    private static ImmutableArray<INamedTypeSymbol> GetDeclaredInterfaces(INamedTypeSymbol symbol, bool isReferenced)
    {
        var interfaces = symbol.Interfaces;
        if (!isReferenced)
        {
            if ((symbol.BaseType is { TypeKind: TypeKind.Error } baseType) && !HasPartialContainingType(symbol))
            {
                interfaces = interfaces.Insert(0, baseType);
            }
        }
        else
        {
            for (var i = 0; i < interfaces.Length - 1; i++)
            {
                var type = interfaces[i];
                foreach (var inherited in type.OriginalDefinition.AllInterfaces)
                {
                    for (var j = interfaces.Length - 1; j > i; j--)
                    {
                        if ((interfaces[j].Name == inherited.Name) &&
                            (type.AllInterfaces.IndexOf(interfaces[j], 0, SymbolEqualityComparer.Default) >= 0))
                        {
                            interfaces = interfaces.RemoveAt(j);
                        }
                    }
                }
            }
        }

        for (var i = 0; i < interfaces.Length; i++)
        {
            if (IsRecordEquatable(interfaces[i], symbol))
            {
                return interfaces.RemoveAt(i);
            }
        }

        return interfaces;
    }

    private static bool IsRecordEquatable(INamedTypeSymbol type, INamedTypeSymbol symbol) =>
        (type.Name == "IEquatable") &&
        symbol.IsRecord &&
        type.HasFullyQualifiedMetadataName("System.IEquatable`1") &&
        SymbolEqualityComparer.Default.Equals(type.TypeArguments[0], symbol);

    private static TypeTraits GetTypeTraits(ITypeSymbol type, bool allowsObsolete, IAssemblySymbol? assembly)
    {
        var traits = type.NullableAnnotation == NullableAnnotation.Annotated ? TypeTraits.NullableReference : TypeTraits.None;
        if (type.SpecialType != SpecialType.None)
        {
            return traits;
        }

        if (type is IArrayTypeSymbol array)
        {
            return traits | GetTypeTraits(array.ElementType, allowsObsolete, assembly);
        }

        if (type is not INamedTypeSymbol named)
        {
            return TypeTraits.NullableReference | TypeTraits.NullableValue | TypeTraits.Unverified;
        }

        if (named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
        {
            return TypeTraits.NullableValue | GetTypeTraits(named.TypeArguments[0], allowsObsolete, assembly);
        }

        if ((named.TypeKind == TypeKind.Error) && IsNamespaceUnknown(named))
        {
            traits |= TypeTraits.UnresolvedName;
        }

        if (allowsObsolete || !IsVerified(named, assembly))
        {
            traits |= CanBeObsolete(named, isError: true) && IsObsoleteError(named) ? TypeTraits.Unverified | TypeTraits.ObsoleteError : TypeTraits.Unverified;
        }

        foreach (var argument in named.TypeArguments)
        {
            traits |= GetTypeTraits(argument, allowsObsolete, assembly);
        }

        return named.ContainingType is { } containingType ? traits | GetTypeTraits(containingType, allowsObsolete: true, assembly) : traits;
    }

    private static bool IsVerified(INamedTypeSymbol type, IAssemblySymbol? assembly)
    {
        if (assembly is null)
        {
            return !type.IsFileLocal;
        }

        return SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, assembly)
            ? (type.DeclaredAccessibility == Accessibility.Public) && type.CanBeReferencedByName
            : type.IsTupleType;
    }

    private static string SelectKey(ITypeSymbol type, string name, TypeTraits traits)
    {
        if (name.IndexOf('(') >= 0)
        {
            return ToKey(type);
        }

        return (traits & (TypeTraits.NullableReference | TypeTraits.NullableValue)) switch
        {
            TypeTraits.None or TypeTraits.NullableValue => name,
            TypeTraits.NullableReference when (name.IndexOf("]?[", StringComparison.Ordinal) < 0) || (name.IndexOf("[,", StringComparison.Ordinal) < 0) => name.Replace("?", string.Empty),
            _ => ToKey(type)
        };
    }

    private static NameScopeModel? SelectInterfaceScope(INamedTypeSymbol symbol, Compilation compilation)
    {
        var references = symbol.DeclaringSyntaxReferences;
        var usings = new List<UsingInfo>();
        foreach (var reference in references)
        {
            if ((reference.GetSyntax() is TypeDeclarationSyntax { BaseList: { } baseList } declaration) &&
                ((references.Length == 1) || ContainsUnresolvedName(baseList, compilation)))
            {
                if (SelectUsings(declaration, compilation) is not { } current)
                {
                    return null;
                }

                usings.AddRange(current);
            }
        }

        return CreateNameScope(symbol, new EquatableArray<UsingInfo>(usings));
    }

    private static bool ContainsUnresolvedName(BaseListSyntax baseList, Compilation compilation)
    {
        var semanticModel = compilation.GetSemanticModel(baseList.SyntaxTree);
        return baseList.Types.Any(x => (semanticModel.GetTypeInfo(x.Type).Type is { } type) && ContainsUnresolvedName(type));
    }

    // TODO
    // 除外指定は名前空間つきの名前 (global:: なし) で比較する。ジェネリックは型引数まで含めた形が対象
    // Exclusions are compared by namespace qualified name without global::; generics match the form including type arguments.
    // TODO
    private static EquatableArray<TypeNameModel> SelectInterfaces(EquatableArray<TypeNameModel> interfaces, EquatableArray<string> ignoreInterfaces, string implementationType, LocationInfo? location, List<DiagnosticInfo> diagnostics)
    {
        List<TypeNameModel>? selected = null;
        for (var i = 0; i < interfaces.Count; i++)
        {
            var interfaceType = interfaces[i];
            var isIgnored = (ignoreInterfaces.Count > 0) && IsIgnoredInterface(interfaceType, ignoreInterfaces);
            if (!isIgnored && interfaceType.IsReferable)
            {
                selected?.Add(interfaceType);
                continue;
            }

            if (!isIgnored)
            {
                diagnostics.Add(new DiagnosticInfo(Diagnostics.InterfaceNotReferable, location, interfaceType.Name.Replace("global::", string.Empty), implementationType.Replace("global::", string.Empty)));
            }

            selected ??= [.. interfaces.AsSpan().Slice(0, i)];
        }

        return selected is null ? interfaces : new(selected.ToArray());
    }

    // TODO
    private static bool IsIgnoredInterface(TypeNameModel interfaceType, EquatableArray<string> ignoreInterfaces)
    {
        var key = interfaceType.Key.Replace("global::", string.Empty);
        var name = interfaceType.Name.Replace("global::", string.Empty);
        foreach (var ignore in ignoreInterfaces)
        {
            if (String.Equals(key, ignore, StringComparison.Ordinal) || String.Equals(name, ignore, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string MakeDisplayName(MethodModel method) =>
        method.Namespace is null ? method.ClassName : method.Namespace + "." + method.ClassName;

    private static bool ContainsTypeParameter(ITypeSymbol type) =>
        type.ContainsType(static x => x is ITypeParameterSymbol);

    // ------------------------------------------------------------
    // Parser : attribute components (属性コンポーネント)
    // ------------------------------------------------------------

    // TODO
    private static ImmutableArray<Result<ComponentTargetModel>> CreateComponentModels(GeneratorAttributeSyntaxContext context, string lifetime)
    {
        if (context.TargetSymbol is not INamedTypeSymbol symbol)
        {
            return [];
        }

        if ((symbol.TypeKind != TypeKind.Class) || symbol.IsAbstract || symbol.IsStatic || (symbol.TypeParameters.Length > 0))
        {
            return [];
        }

        var location = LocationInfo.CreateFrom(context.TargetNode);
        var compilation = context.SemanticModel.Compilation;
        if (!IsReferable(symbol, compilation) || IsObsoleteErrorClass(symbol))
        {
            return [Results.Error<ComponentTargetModel>(new DiagnosticInfo(Diagnostics.ComponentNotReferable, location, symbol.ToDisplayString()))];
        }

        var factory = CreateFactoryModel(symbol, compilation);
        if (!factory.HasPublicConstructor)
        {
            return [Results.Error<ComponentTargetModel>(new DiagnosticInfo(Diagnostics.ComponentMissingPublicConstructor, location, symbol.ToDisplayString()))];
        }

        EquatableArray<TypeNameModel>? interfaces = null;
        NameScopeModel? interfaceScope = null;
        var filePath = context.TargetNode.SyntaxTree.FilePath;
        var spanStart = context.TargetNode.SpanStart;

        var models = ImmutableArray.CreateBuilder<Result<ComponentTargetModel>>(context.Attributes.Length);
        foreach (var attribute in context.Attributes)
        {
            string? asType = null;
            string? asTypeName = null;
            string? keyLiteral = null;
            var isKeyExpression = false;
            string? tracking = null;
            var withInterfaces = false;
            NameScopeModel? scope = null;
            DiagnosticInfo? error = null;
            foreach (var argument in attribute.NamedArguments)
            {
                if (argument.Key == "As")
                {
                    if (argument.Value.Value is ITypeSymbol asSymbol)
                    {
                        asType = ToKey(asSymbol);
                        asTypeName = ToName(asSymbol);
                        scope = SelectServiceScope(symbol, asSymbol, attribute, compilation);
                    }
                }
                else if (argument.Key == "Key")
                {
                    if (!IsNullKey(argument.Value))
                    {
                        keyLiteral = SelectKeyLiteral(argument.Value, compilation);
                        if (keyLiteral is null)
                        {
                            keyLiteral = CreateKeyExpression(symbol, attribute, lifetime, factory.ImplementationType);
                            isKeyExpression = true;
                        }
                    }
                }
                else if (argument.Key == "WithInterfaces")
                {
                    withInterfaces = argument.Value.Value is true;
                }
                else if (argument.Key == "Tracking")
                {
                    tracking = argument.Value.Value switch
                    {
                        1 => "Enabled",
                        2 => "Disabled",
                        _ => null
                    };

                    if (!argument.Value.IsDefinedEnumValue())
                    {
                        error = new DiagnosticInfo(Diagnostics.UndefinedEnumValue, location, argument.Key, Convert.ToString(argument.Value.Value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);
                    }
                }
            }

            EquatableArray<TypeNameModel> componentInterfaces = [];
            if (withInterfaces && (asType is null))
            {
                componentInterfaces = interfaces ??= CollectInterfaces(symbol, compilation, isReferenced: false, out interfaceScope);
                scope = interfaceScope;
            }

            models.Add(error is not null
                ? Results.Error<ComponentTargetModel>(error)
                : Results.Success(new ComponentTargetModel(
                    factory,
                    lifetime,
                    asType,
                    asTypeName,
                    keyLiteral,
                    isKeyExpression,
                    tracking,
                    withInterfaces,
                    componentInterfaces,
                    scope,
                    filePath,
                    spanStart,
                    location)));
        }

        return models.ToImmutable();
    }

    private static string CreateKeyExpression(INamedTypeSymbol symbol, AttributeData attribute, string lifetime, string implementationType)
    {
        var attributeName = $"global::BunnyTail.DependencyInjection.{lifetime}Attribute";
        var index = symbol.GetAttributes()
            .TakeWhile(x => !ReferenceEquals(x, attribute))
            .Count(x => SymbolEqualityComparer.Default.Equals(x.AttributeClass, attribute.AttributeClass));
        return $"(({attributeName})typeof({implementationType}).GetCustomAttributes(typeof({attributeName}), false)[{index}]).Key";
    }

    // ------------------------------------------------------------
    // Parser : Add* invocation collection (Add* 呼び出し収集)
    // ------------------------------------------------------------

    // TODO
    private static bool IsAddInvocationSyntax(SyntaxNode node)
    {
        if (node is not InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } invocation)
        {
            return false;
        }

        return member.Name.Identifier.ValueText switch
        {
            "AddSingleton" or "AddScoped" or "AddTransient" or
            "AddKeyedSingleton" or "AddKeyedScoped" or "AddKeyedTransient" or
            "TryAddSingleton" or "TryAddScoped" or "TryAddTransient" or
            "TryAddKeyedSingleton" or "TryAddKeyedScoped" or "TryAddKeyedTransient" or
            "Activate" => true,
            "Add" or "TryAdd" or "TryAddEnumerable" or "Replace" => IsDescriptorArgumentSyntax(invocation),
            _ => false
        };
    }

    private static bool IsDescriptorArgumentSyntax(InvocationExpressionSyntax invocation)
    {
        if (invocation.ArgumentList.Arguments.Count != 1)
        {
            return false;
        }

        var name = invocation.ArgumentList.Arguments[0].Expression switch
        {
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } => member.Name.Identifier.ValueText,
            InvocationExpressionSyntax { Expression: SimpleNameSyntax simple } => simple.Identifier.ValueText,
            ObjectCreationExpressionSyntax { Type: QualifiedNameSyntax qualified } => qualified.Right.Identifier.ValueText,
            ObjectCreationExpressionSyntax { Type: SimpleNameSyntax simple } => simple.Identifier.ValueText,
            ImplicitObjectCreationExpressionSyntax creation when creation.ArgumentList.Arguments.Any(static x => x.Expression is TypeOfExpressionSyntax) => "ServiceDescriptor",
            _ => null
        };
        return name is "Singleton" or "Scoped" or "Transient" or "Describe" or "ServiceDescriptor";
    }

    private static bool IsOpenGenericInvocationSyntax(SyntaxNode node) =>
        node is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "AddSingleton" or "AddScoped" or "AddTransient" or "TryAddSingleton" or "TryAddScoped" or "TryAddTransient" }, ArgumentList.Arguments: { Count: 2 } arguments } &&
        (arguments[0].Expression is TypeOfExpressionSyntax { Type: var service }) &&
        (arguments[1].Expression is TypeOfExpressionSyntax { Type: var implementation }) &&
        IsUnboundGenericName(service) &&
        IsUnboundGenericName(implementation);

    private static bool IsUnboundGenericName(TypeSyntax type) => type switch
    {
        GenericNameSyntax generic => generic.IsUnboundGenericName,
        QualifiedNameSyntax qualified => IsUnboundGenericName(qualified.Right),
        AliasQualifiedNameSyntax alias => IsUnboundGenericName(alias.Name),
        _ => false
    };

    // TODO
    private static Result<CollectedTargetModel>? CreateCollectedModel(GeneratorSyntaxContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;
        if (GetInvokedMethod(context.SemanticModel, invocation) is not { } method)
        {
            return null;
        }

        var methodName = method.Name;
        var containingType = method.ContainingType?.ToDisplayString();

        // Activate 呼び出し収集。登録には一切参加せず、対象型のファクトリ生成のみを行う (ActivationOnly)
        // Activate invocation collection: factory generation only for the target type, never joins registrations (ActivationOnly).
        if (methodName == "Activate")
        {
            if (containingType is not (GeneratedServiceProviderName or ServiceProviderScopeName or TypeActivatorName))
            {
                return null;
            }

            ITypeSymbol? activateTarget = null;
            if (method.TypeArguments.Length == 1)
            {
                activateTarget = method.TypeArguments[0];
            }
            else if ((invocation.ArgumentList.Arguments.Count == 1) &&
                     (invocation.ArgumentList.Arguments[0].Expression is TypeOfExpressionSyntax activateTypeOf))
            {
                activateTarget = context.SemanticModel.GetTypeInfo(activateTypeOf.Type).Type;
            }

            if (activateTarget is null)
            {
                return null;
            }

            return CreateCollectedModelCore(context, invocation, activateTarget, activateTarget, "Transient", CollectedKinds.ActivationOnly, isTryAdd: false);
        }

        // ServiceDescriptor 引数形: Add / TryAdd / TryAddEnumerable(ServiceDescriptor.{Lifetime}<S, I>())。
        // Describe・typeof 形・factory/instance 形の descriptor は、ファクトリを生成せず、登録があることだけを記録する
        // ServiceDescriptor argument shapes: Add / TryAdd / TryAddEnumerable(ServiceDescriptor.{Lifetime}<S, I>()).
        // Describe, typeof and factory/instance shaped descriptors generate no factory and only record the registration.
        if (methodName is "Add" or "TryAdd" or "TryAddEnumerable" or "Replace")
        {
            if (containingType is not (ServiceDescriptorCollectionName or ServiceCollectionDescriptorExtensionsName))
            {
                return null;
            }

            if ((invocation.ArgumentList.Arguments.Count != 1) ||
                (context.SemanticModel.GetSymbolInfo(invocation.ArgumentList.Arguments[0].Expression).Symbol is not IMethodSymbol descriptorMethod) ||
                (descriptorMethod.ContainingType?.ToDisplayString() != ServiceDescriptorName))
            {
                return null;
            }

            if (descriptorMethod.Parameters.Any(static x => x.Name == "serviceKey"))
            {
                return null;
            }

            var descriptorArguments = invocation.ArgumentList.Arguments[0].Expression switch
            {
                InvocationExpressionSyntax descriptorInvocation => descriptorInvocation.ArgumentList,
                BaseObjectCreationExpressionSyntax descriptorCreation => descriptorCreation.ArgumentList,
                _ => null
            };
            var descriptorLifetime = descriptorMethod.Name switch
            {
                "Singleton" => "Singleton",
                "Scoped" => "Scoped",
                "Transient" => "Transient",
                _ => ReadDescriptorLifetime(context.SemanticModel, descriptorMethod, descriptorArguments)
            };

            if ((methodName == "Replace") || (descriptorLifetime is null) || (descriptorMethod.TypeArguments.Length == 0) || HasFactoryOrInstanceParameter(descriptorMethod))
            {
                return CreateServiceOnlyModel(
                    invocation,
                    descriptorMethod.TypeArguments.Length > 0 ? descriptorMethod.TypeArguments[0] : ReadTypeOfArgument(context.SemanticModel, descriptorArguments),
                    descriptorLifetime,
                    methodName == "Replace" ? CollectedKinds.AnalysisOnly : CollectedKinds.ServiceOnly,
                    methodName == "TryAdd");
            }

            // TryAddEnumerable は複数登録の合成が前提なので、前提には参加させずファクトリ生成のみ
            // TryAddEnumerable implies multi-registration composition, so it only generates factories and never joins assumptions.
            var descriptorKind = methodName == "TryAddEnumerable" ? CollectedKinds.FactoryOnly : CollectedKinds.Direct;
            return CreateCollectedModelCore(
                context,
                invocation,
                descriptorMethod.TypeArguments[0],
                descriptorMethod.TypeArguments[descriptorMethod.TypeArguments.Length - 1],
                descriptorLifetime,
                descriptorKind,
                methodName == "TryAdd");
        }

        // Add* / TryAdd* / AddKeyed* / TryAddKeyed* (ジェネリック + 非ジェネリック typeof オーバーロード)
        // Add* / TryAdd* / AddKeyed* / TryAddKeyed* (generic and non-generic typeof overloads).
        var (lifetime, keyed) = methodName switch
        {
            "AddSingleton" or "TryAddSingleton" => ("Singleton", false),
            "AddScoped" or "TryAddScoped" => ("Scoped", false),
            "AddTransient" or "TryAddTransient" => ("Transient", false),
            "AddKeyedSingleton" or "TryAddKeyedSingleton" => ("Singleton", true),
            "AddKeyedScoped" or "TryAddKeyedScoped" => ("Scoped", true),
            "AddKeyedTransient" or "TryAddKeyedTransient" => ("Transient", true),
            _ => (null, false)
        };
        if (lifetime is null)
        {
            return null;
        }

        var isTryAdd = methodName.StartsWith("TryAdd", StringComparison.Ordinal);

        if (containingType is not (ServiceCollectionExtensionsName or ServiceCollectionDescriptorExtensionsName or TrackingServiceCollectionExtensionsName))
        {
            return null;
        }

        // factory/instance オーバーロード (delegate / 型引数の実引数) はコンテナが型をインスタンス化しないため、登録があることだけを記録する
        // Factory/instance overloads (delegates or instance arguments) only record the registration because the container does not instantiate the type.
        if (HasFactoryOrInstanceParameter(method))
        {
            return keyed
                ? null
                : CreateServiceOnlyModel(invocation, method.TypeArguments.Length > 0 ? method.TypeArguments[0] : ReadTypeOfArgument(context.SemanticModel, invocation.ArgumentList), lifetime, CollectedKinds.ServiceOnly, isTryAdd);
        }

        ITypeSymbol serviceArgument;
        ITypeSymbol implementationArgument;
        if (method.TypeArguments.Length > 0)
        {
            serviceArgument = method.TypeArguments[0];
            implementationArgument = method.TypeArguments[method.TypeArguments.Length - 1];
        }
        else
        {
            // 非ジェネリック typeof オーバーロード。typeof 引数の先頭 = サービス、末尾 = 実装 (1 つなら自己登録)。
            // open generic 定義は openGenericProvider の担当なのでここでは対象外 (下の unbound 判定で除外)
            // Non-generic typeof overloads: the first typeof argument is the service and the last the implementation
            // (self registration when only one). Open generic definitions belong to openGenericProvider and are
            // rejected by the unbound check below.
            var typeofTypes = new List<ITypeSymbol>();
            foreach (var argument in invocation.ArgumentList.Arguments)
            {
                if ((argument.Expression is TypeOfExpressionSyntax typeOf) &&
                    (context.SemanticModel.GetTypeInfo(typeOf.Type).Type is { } typeSymbol))
                {
                    typeofTypes.Add(typeSymbol);
                }
            }

            if (typeofTypes.Count == 0)
            {
                return null;
            }

            serviceArgument = typeofTypes[0];
            implementationArgument = typeofTypes[typeofTypes.Count - 1];
        }

        return CreateCollectedModelCore(context, invocation, serviceArgument, implementationArgument, lifetime, keyed ? CollectedKinds.Keyed : CollectedKinds.Direct, isTryAdd);
    }

    private static IMethodSymbol? GetInvokedMethod(SemanticModel semanticModel, InvocationExpressionSyntax invocation)
    {
        if (semanticModel.GetSymbolInfo(invocation).Symbol is IMethodSymbol method)
        {
            return method;
        }

        if ((invocation.Expression is not MemberAccessExpressionSyntax member) || !IsChainedAfterGeneratedComponents(member.Expression))
        {
            return null;
        }

        var receiver = SyntaxFactory.ParseExpression("default(global::" + ServiceCollectionName + ")");
        var replaced = invocation.WithExpression(member.WithExpression(receiver));
        return semanticModel.GetSpeculativeSymbolInfo(invocation.SpanStart, replaced, SpeculativeBindingOption.BindAsExpression).Symbol as IMethodSymbol;
    }

    private static bool IsChainedAfterGeneratedComponents(ExpressionSyntax expression)
    {
        while (expression is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member })
        {
            if (member.Name.Identifier.ValueText == "AddGeneratedComponents")
            {
                return true;
            }

            expression = member.Expression;
        }

        return false;
    }

    // TODO
    private static bool HasFactoryOrInstanceParameter(IMethodSymbol method)
    {
        // 構築済みジェネリックでは AddSingleton<T>(T instance) の T が置換済みなので、定義側を見る
        // In a constructed generic, T of AddSingleton<T>(T instance) is already substituted, so the definition is inspected.
        foreach (var parameter in method.OriginalDefinition.Parameters)
        {
            if ((parameter.Type.TypeKind == TypeKind.Delegate) ||
                (parameter.Type is ITypeParameterSymbol) ||
                ((parameter.Type.SpecialType == SpecialType.System_Object) && (parameter.Name != "serviceKey")))
            {
                return true;
            }
        }

        return false;
    }

    private static ITypeSymbol? ReadTypeOfArgument(SemanticModel semanticModel, ArgumentListSyntax? arguments)
    {
        if (arguments is null)
        {
            return null;
        }

        foreach (var argument in arguments.Arguments)
        {
            if (argument.Expression is TypeOfExpressionSyntax typeOf)
            {
                return semanticModel.GetTypeInfo(typeOf.Type).Type;
            }
        }

        return null;
    }

    private static string? ReadDescriptorLifetime(SemanticModel semanticModel, IMethodSymbol descriptorMethod, ArgumentListSyntax? arguments)
    {
        if (descriptorMethod.Parameters.Any(static x => x.Name is "instance" or "implementationInstance"))
        {
            return "Singleton";
        }

        if (arguments is null)
        {
            return null;
        }

        foreach (var argument in arguments.Arguments)
        {
            if ((semanticModel.GetTypeInfo(argument.Expression).Type?.ToDisplayString() == ServiceLifetimeName) &&
                (semanticModel.GetConstantValue(argument.Expression) is { HasValue: true, Value: int value }))
            {
                return value switch
                {
                    0 => "Singleton",
                    1 => "Scoped",
                    2 => "Transient",
                    _ => null
                };
            }
        }

        return null;
    }

    private static Result<CollectedTargetModel>? CreateServiceOnlyModel(InvocationExpressionSyntax invocation, ITypeSymbol? service, string? lifetime, byte kind, bool isTryAdd)
    {
        if (service is null)
        {
            return null;
        }

        if (((service as INamedTypeSymbol)?.IsUnboundGenericType ?? false) || ContainsTypeParameter(service))
        {
            return null;
        }

        return Results.Success(new CollectedTargetModel(null, ToKey(service), null, lifetime, kind, [], invocation.SyntaxTree.FilePath, invocation.SpanStart, isTryAdd));
    }

    // TODO
    private static Result<CollectedTargetModel>? CreateCollectedModelCore(GeneratorSyntaxContext context, InvocationExpressionSyntax invocation, ITypeSymbol serviceArgument, ITypeSymbol implementationArgument, string lifetime, byte kind, bool isTryAdd)
    {
        if (implementationArgument is not INamedTypeSymbol implementationSymbol)
        {
            return null;
        }

        if (implementationSymbol.IsAbstract || (implementationSymbol.TypeKind != TypeKind.Class))
        {
            return null;
        }

        // closed generic は対象 (new Foo<int>() は生成可能)。open generic 定義と型パラメータを含む場合は対象外
        // Closed generics are eligible (new Foo<int>() can be generated); open generic definitions and types
        // containing type parameters are not.
        if (implementationSymbol.IsUnboundGenericType || implementationSymbol.TypeArguments.Any(ContainsTypeParameter))
        {
            var members = SelectReflectedMembers(implementationSymbol.OriginalDefinition);
            return members.Count > 0
                ? Results.Success(new CollectedTargetModel(null, string.Empty, null, null, CollectedKinds.ActivationOnly, members, invocation.SyntaxTree.FilePath, invocation.SpanStart))
                : null;
        }

        // 生成ファクトリ (new 直書き) が現在のアセンブリから参照できること
        // The generated factory (literal new) must be able to refer to the type from the current assembly.
        var serviceType = ToKey(serviceArgument);
        if (!IsReferable(implementationSymbol, context.SemanticModel.Compilation))
        {
            return new Result<CollectedTargetModel>(
                new CollectedTargetModel(null, serviceType, null, lifetime, kind, SelectReflectedMembers(implementationSymbol.OriginalDefinition), invocation.SyntaxTree.FilePath, invocation.SpanStart, isTryAdd),
                new EquatableArray<DiagnosticInfo>([new DiagnosticInfo(Diagnostics.ImplementationNotReferable, LocationInfo.CreateFrom(invocation), implementationSymbol.ToDisplayString())]));
        }

        var factory = CreateFactoryModel(implementationSymbol, context.SemanticModel.Compilation);
        return Results.Success((kind == CollectedKinds.Keyed ? factory.EligibleKeyed : factory.EligibleUnkeyed)
            ? new CollectedTargetModel(factory, serviceType, ContainsUnresolvedName(serviceArgument) ? null : ToName(serviceArgument), lifetime, kind, [], invocation.SyntaxTree.FilePath, invocation.SpanStart, isTryAdd)
            : new CollectedTargetModel(null, serviceType, null, lifetime, kind, factory.HasReflectedMember ? CreateReflectedMembers(implementationSymbol) : [], invocation.SyntaxTree.FilePath, invocation.SpanStart, isTryAdd));
    }

    private static EquatableArray<ReflectedMemberModel> SelectReflectedMembers(INamedTypeSymbol symbol) =>
        CanHaveReflectedMember(symbol) ? CreateReflectedMembers(symbol) : [];

    private static EquatableArray<ReflectedMemberModel> CreateReflectedMembers(INamedTypeSymbol symbol)
    {
        List<ReflectedMemberModel>? members = null;
        foreach (var (property, _) in GetInjectProperties(symbol))
        {
            AddReflectedMembers(members ??= [], property);
        }

        if ((SelectPostConstruct(symbol, out _) is { } postConstruct) && (FindPostConstructMethod(symbol, postConstruct) is { } method))
        {
            (members ??= []).Add(CreateReflectedMember(method));
        }

        return members is null ? [] : new EquatableArray<ReflectedMemberModel>(members);
    }

    private static bool CanHaveReflectedMember(INamedTypeSymbol symbol)
    {
        for (var type = symbol; type is { SpecialType: not SpecialType.System_Object }; type = type.BaseType)
        {
            var references = type.DeclaringSyntaxReferences;
            if (references.IsEmpty)
            {
                return true;
            }

            foreach (var reference in references)
            {
                if ((reference.GetSyntax() is TypeDeclarationSyntax declaration) && (HasPostConstruct(declaration.AttributeLists) || HasInjectProperty(declaration)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasPostConstruct(SyntaxList<AttributeListSyntax> attributeLists)
    {
        foreach (var attributeList in attributeLists)
        {
            foreach (var attribute in attributeList.Attributes)
            {
                if ((attribute.ArgumentList is { } argumentList) && argumentList.Arguments.Any(static x => x.NameEquals?.Name.Identifier.ValueText == "PostConstruct"))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasInjectProperty(TypeDeclarationSyntax declaration)
    {
        foreach (var member in declaration.Members)
        {
            if ((member is PropertyDeclarationSyntax property) && HasInjectAttribute(property.AttributeLists))
            {
                return true;
            }
        }

        return (declaration is RecordDeclarationSyntax { ParameterList: { } parameterList }) && parameterList.Parameters.Any(static x => HasInjectAttribute(x.AttributeLists));
    }

    // ------------------------------------------------------------
    // Parser : open generic registrations (open generic 登録と閉型使用)
    // ------------------------------------------------------------

    // 定義キー: "global::Ns.Name`arity"。unbound と constructed の両方から同じキーを作る
    // Definition key "global::Ns.Name`arity", produced identically from unbound and constructed symbols.
    // TODO
    private static string DefinitionKey(INamedTypeSymbol symbol)
    {
        var display = symbol.ConstructedFrom.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var index = display.IndexOf('<');
        var name = index >= 0 ? display.Substring(0, index) : display;
        return name + "`" + symbol.Arity.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static GenericNameSyntax? FindGenericName(TypeSyntax? type) => type switch
    {
        GenericNameSyntax generic => generic,
        QualifiedNameSyntax qualified => FindGenericName(qualified.Right) ?? FindGenericName(qualified.Left),
        NullableTypeSyntax nullable => FindGenericName(nullable.ElementType),
        AliasQualifiedNameSyntax alias => FindGenericName(alias.Name),
        _ => null
    };

    // TODO
    private static OpenGenericModel? CreateOpenGenericModel(GeneratorSyntaxContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;
        if (GetInvokedMethod(context.SemanticModel, invocation) is not { } method)
        {
            return null;
        }

        // 生成物にライフタイムは出ない (実行時の descriptor が決める) ので、ここでは対象呼び出しかの絞り込みにだけ使う
        // The lifetime never reaches the output (the runtime descriptor decides it), so it only filters the invocation here.
        if ((method.Name is not ("AddSingleton" or "TryAddSingleton" or "AddScoped" or "TryAddScoped" or "AddTransient" or "TryAddTransient")) ||
            (method.TypeArguments.Length != 0))
        {
            return null;
        }

        var containingType = method.ContainingType?.ToDisplayString();
        if (containingType is not (ServiceCollectionExtensionsName or ServiceCollectionDescriptorExtensionsName))
        {
            return null;
        }

        // typeof(IRepo<>) と typeof(Repo<>) の 2 引数形のみ対象
        // Only the two-argument form with unbound typeof expressions is collected.
        var arguments = invocation.ArgumentList.Arguments;
        if ((arguments.Count != 2) ||
            (arguments[0].Expression is not TypeOfExpressionSyntax serviceTypeOf) ||
            (arguments[1].Expression is not TypeOfExpressionSyntax implementationTypeOf))
        {
            return null;
        }

        if ((context.SemanticModel.GetTypeInfo(serviceTypeOf.Type).Type is not INamedTypeSymbol service) ||
            (context.SemanticModel.GetTypeInfo(implementationTypeOf.Type).Type is not INamedTypeSymbol implementation) ||
            !service.IsUnboundGenericType ||
            !implementation.IsUnboundGenericType ||
            (service.Arity != implementation.Arity))
        {
            return null;
        }

        var implementationDefinition = implementation.ConstructedFrom;
        if (implementationDefinition.IsAbstract || (implementationDefinition.TypeKind != TypeKind.Class))
        {
            return null;
        }

        var metadataName = TryGetMetadataNameForDefinition(implementationDefinition);
        if (metadataName is null)
        {
            return null;
        }

        return new OpenGenericModel(
            DefinitionKey(service),
            service.Name,
            (ushort)service.Arity,
            metadataName,
            invocation.SyntaxTree.FilePath,
            invocation.SpanStart,
            method.Name.StartsWith("TryAdd", StringComparison.Ordinal));
    }

    // open generic 定義自体のメタデータ名 ("Ns.Repo`1")
    // Metadata name of the open generic definition itself ("Ns.Repo`1").
    // TODO
    private static string? TryGetMetadataNameForDefinition(INamedTypeSymbol definition)
    {
        var parts = new List<string> { definition.MetadataName };
        for (var containing = definition.ContainingType; containing is not null; containing = containing.ContainingType)
        {
            if (containing.Arity != 0)
            {
                return null;
            }

            parts.Insert(0, containing.MetadataName);
        }

        var ns = definition.ContainingNamespace;
        var nested = String.Join("+", parts);
        return (ns is null) || ns.IsGlobalNamespace ? nested : ToSignature(ns) + "." + nested;
    }

    // TODO
    private static bool IsGenericUsageSyntax(SyntaxNode node) =>
        FindGenericName(GetUsageType(node)) is not null;

    private static TypeSyntax? GetUsageType(SyntaxNode node) => node switch
    {
        TypeOfExpressionSyntax typeOf => typeOf.Type,
        ParameterSyntax parameter => parameter.Type,
        PropertyDeclarationSyntax property => property.Type,
        _ => null
    };

    private static ClosedGenericUsageModel? CreateGenericUsageModel(SyntaxNode node)
    {
        var type = GetUsageType(node);
        if ((type is null) || (FindGenericName(type) is not { } name))
        {
            return null;
        }

        return new ClosedGenericUsageModel(name.Identifier.ValueText, name.Arity, node.SyntaxTree.FilePath, type.SpanStart, type.Span.Length);
    }

    // [GenerateComponentFactory] の対象型からファクトリモデルを作る。生成コードは対象型を直接 new するため、
    // public にアクセスできる具象クラス (使用可能な public コンストラクタつき) だけを受け付ける
    // Builds factory models from [GenerateComponentFactory] targets. The generated code news the type up directly, so only
    // publicly accessible concrete classes with a usable public constructor are accepted.
    // TODO
    private static ImmutableArray<Result<FactoryModel>> CreateGenerateComponentFactoryModels(GeneratorAttributeSyntaxContext context)
    {
        var compilation = context.SemanticModel.Compilation;
        var models = ImmutableArray.CreateBuilder<Result<FactoryModel>>(context.Attributes.Length);
        foreach (var attribute in context.Attributes)
        {
            var location = LocationInfo.CreateFrom(attribute.ApplicationSyntaxReference?.GetSyntax() ?? context.TargetNode);
            if ((attribute.ConstructorArguments.Length != 1) ||
                (attribute.ConstructorArguments[0].Value is not INamedTypeSymbol type))
            {
                continue;
            }

            string? postConstruct = null;
            foreach (var argument in attribute.NamedArguments)
            {
                if ((argument.Key == "PostConstruct") && (argument.Value.Value is string value))
                {
                    postConstruct = value;
                }
            }

            var displayName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            if (type.IsAbstract ||
                type.IsStatic ||
                (type.TypeKind != TypeKind.Class) ||
                type.IsUnboundGenericType ||
                ContainsTypeParameter(type) ||
                !IsReferable(type, compilation))
            {
                models.Add(Results.Error<FactoryModel>(new DiagnosticInfo(Diagnostics.InvalidGenerateComponentFactoryTarget, location, displayName)));
                continue;
            }

            var factory = CreateFactoryModel(type, compilation);
            if (!factory.EligibleUnkeyed)
            {
                models.Add(Results.Error<FactoryModel>(new DiagnosticInfo(Diagnostics.InvalidGenerateComponentFactoryTarget, location, displayName)));
                continue;
            }

            // PostConstruct 指定は属性由来の値より優先する。妥当でなければ BTDI0202
            // The PostConstruct specification wins over the attribute derived value; an invalid one reports BTDI0202.
            if (postConstruct is not null)
            {
                if (FindPostConstructMethod(type, postConstruct) is not { } method)
                {
                    models.Add(Results.Error<FactoryModel>(new DiagnosticInfo(Diagnostics.InvalidPostConstruct, location, postConstruct, displayName)));
                    continue;
                }

                factory = factory with { PostConstruct = postConstruct, InvalidPostConstruct = false, ConflictingPostConstruct = false };
                if (!IsDeclaredByImplementation(method, type, factory.ImplementationType, compilation))
                {
                    factory = factory with { ReflectedMembers = new EquatableArray<ReflectedMemberModel>([.. factory.ReflectedMembers, CreateReflectedMember(method)]) };
                }
            }

            models.Add(Results.Success(factory));
        }

        return models.ToImmutable();
    }

    // ------------------------------------------------------------
    // Parser : convention registration method (規約登録メソッド)
    // ------------------------------------------------------------

    // TODO
    private static Result<MethodModel> CreateMethodModel(GeneratorAttributeSyntaxContext context)
    {
        var syntax = (MethodDeclarationSyntax)context.TargetNode;
        if (context.TargetSymbol is not IMethodSymbol symbol)
        {
            return Results.Error<MethodModel>(new DiagnosticInfo(Diagnostics.InvalidMethodDefinition, LocationInfo.CreateFrom(syntax), context.TargetSymbol.Name));
        }

        if (!symbol.IsStatic ||
            !symbol.IsPartialDefinition ||
            !symbol.IsExtensionMethod ||
            (symbol.Parameters.Length != 1) ||
            !IsServiceCollection(symbol.Parameters[0].Type) ||
            !IsServiceCollection(symbol.ReturnType))
        {
            return Results.Error<MethodModel>(new DiagnosticInfo(Diagnostics.InvalidMethodDefinition, LocationInfo.CreateFrom(syntax), symbol.Name));
        }

        var patterns = new List<PatternModel>();
        foreach (var attribute in context.Attributes)
        {
            if (attribute.ConstructorArguments.Length != 2)
            {
                continue;
            }

            var lifetime = attribute.ConstructorArguments[0].Value is int value
                ? value switch { 1 => "Singleton", 2 => "Scoped", _ => "Transient" }
                : "Transient";
            var invalidLifetime = attribute.ConstructorArguments[0].IsDefinedEnumValue()
                ? null
                : Convert.ToString(attribute.ConstructorArguments[0].Value, System.Globalization.CultureInfo.InvariantCulture);
            var pattern = attribute.ConstructorArguments[1].Value as string ?? string.Empty;
            string? ns = null;
            string? assembly = null;
            string? patternAsType = null;
            string? patternAsTypeName = null;
            NameScopeModel? patternScope = null;
            var patternWithInterfaces = false;
            foreach (var argument in attribute.NamedArguments)
            {
                if (argument.Key == "Namespace")
                {
                    ns = argument.Value.Value as string;
                }
                else if (argument.Key == "Assembly")
                {
                    assembly = argument.Value.Value as string;
                }
                else if (argument.Key == "As")
                {
                    if (argument.Value.Value is ITypeSymbol asSymbol)
                    {
                        patternAsType = ToKey(asSymbol);
                        patternAsTypeName = ToName(asSymbol);
                        patternScope = SelectServiceScope(symbol.ContainingType, asSymbol, attribute, context.SemanticModel.Compilation);
                    }
                }
                else if (argument.Key == "WithInterfaces")
                {
                    patternWithInterfaces = argument.Value.Value is true;
                }
            }

            patterns.Add(new PatternModel(
                lifetime,
                invalidLifetime,
                pattern,
                ns,
                assembly,
                patternAsType,
                patternAsTypeName,
                patternScope,
                patternWithInterfaces,
                LocationInfo.CreateFrom(syntax)));
        }

        var containingNamespace = symbol.ContainingType.ContainingNamespace.IsGlobalNamespace
            ? null
            : symbol.ContainingType.ContainingNamespace.ToDisplayString();

        return Results.Success(new MethodModel(
            containingNamespace,
            symbol.ContainingType.Name,
            symbol.GetImplementationSignature(syntax),
            CSharpIdentifier.Escape(symbol.Parameters[0].Name),
            new EquatableArray<PatternModel>(patterns),
            LocationInfo.CreateFrom(syntax)));
    }

    private static bool IsServiceCollection(ITypeSymbol type) =>
        type.HasFullyQualifiedMetadataName(ServiceCollectionName) && (type.NullableAnnotation != NullableAnnotation.Annotated);

    // ------------------------------------------------------------
    // Parser : convention candidates (規約マッチ候補)
    // ------------------------------------------------------------

    private static EquatableArray<CandidateModel> CollectCandidates(ImmutableArray<Result<MethodModel>> methods, Compilation compilation, CancellationToken token)
    {
        var regexes = new List<Regex>();
        var withInterfaces = false;
        foreach (var method in methods)
        {
            if (!method.HasValue)
            {
                continue;
            }

            foreach (var pattern in method.Value.Patterns)
            {
                if ((pattern.Assembly is null) && (CreateRegex(pattern.Pattern) is { } regex))
                {
                    regexes.Add(regex);
                    withInterfaces |= pattern.WithInterfaces && (pattern.AsType is null);
                }
            }
        }

        if (regexes.Count == 0)
        {
            return [];
        }

        var candidates = new List<CandidateModel>();
        foreach (var symbol in compilation.GetSymbolsWithName(name => regexes.Exists(x => x.IsMatch(name)), SymbolFilter.Type, token))
        {
            if ((symbol is not INamedTypeSymbol { TypeKind: TypeKind.Class, IsAbstract: false, IsStatic: false, Arity: 0 } type) ||
                IsObsoleteErrorClass(type) ||
                (type.DeclaringSyntaxReferences.Length == 0))
            {
                continue;
            }

            var declaration = type.DeclaringSyntaxReferences[0];
            NameScopeModel? scope = null;
            var interfaces = withInterfaces ? CollectInterfaces(type, compilation, isReferenced: false, out scope) : [];
            candidates.Add(new CandidateModel(
                type.ContainingNamespace.IsGlobalNamespace ? string.Empty : ToSignature(type.ContainingNamespace),
                type.Name,
                CreateFactoryModel(type, compilation),
                null,
                interfaces,
                scope,
                IsReferable(type, compilation),
                declaration.SyntaxTree.FilePath,
                declaration.Span.Start));
        }

        return new(candidates
            .OrderBy(static x => x.FilePath, StringComparer.Ordinal)
            .ThenBy(static x => x.SpanStart)
            .ToArray());
    }

    // ------------------------------------------------------------
    // Generator
    // ------------------------------------------------------------

    // TODO
    private static Result<GenerationModel> Analyze(GenerationInput input)
    {
        var (singletons, scopeds, transients, collected, methods, candidates, generateComponentFactoryTargets, externalScan, closedGenerics, assemblyName, referencedModules, ignoreInterfaces) = input;

        var diagnostics = new List<DiagnosticInfo>();
        foreach (var method in methods)
        {
            diagnostics.AddRange(method.Diagnostics);
        }

        var componentResults = singletons.Concat(scopeds).Concat(transients).ToArray();
        foreach (var component in componentResults)
        {
            diagnostics.AddRange(component.Diagnostics);
        }

        var components = componentResults.SelectValue()
            .OrderBy(static x => x.FilePath, StringComparer.Ordinal)
            .ThenBy(static x => x.SpanStart)
            .ToArray();
        for (var i = 0; i < components.Length; i++)
        {
            var component = components[i];
            if (component.Interfaces.Count > 0)
            {
                components[i] = component with { Interfaces = SelectInterfaces(component.Interfaces, ignoreInterfaces, component.Factory.ImplementationTypeName, component.Location, diagnostics) };
            }
        }

        foreach (var model in collected)
        {
            diagnostics.AddRange(model.Diagnostics);
        }

        var sortedCollected = collected.SelectValue()
            .OrderBy(static x => x.FilePath, StringComparer.Ordinal)
            .ThenBy(static x => x.SpanStart)
            .ToArray();
        ReverseChainedInvocations(sortedCollected);

        var factoryTargets = generateComponentFactoryTargets.SelectValue().ToArray();
        var initializerFactories = SelectInitializerFactories(factoryTargets);

        // 規約マッチ (メソッドごと)
        // Convention matching (per method).
        var allCandidates = candidates.Concat(externalScan.Candidates).ToArray();
        var conventionMethods = new List<ConventionMethodModel>();
        foreach (var method in methods)
        {
            if (!method.HasValue)
            {
                continue;
            }

            var registrations = new List<ConventionRegistrationModel>();
            foreach (var pattern in method.Value.Patterns)
            {
                if (pattern.InvalidLifetime is not null)
                {
                    diagnostics.Add(new DiagnosticInfo(Diagnostics.UndefinedEnumValue, pattern.Location ?? method.Value.Location, "Lifetime", pattern.InvalidLifetime));
                    continue;
                }

                var regex = CreateRegex(pattern.Pattern);
                if (regex is null)
                {
                    diagnostics.Add(new DiagnosticInfo(Diagnostics.InvalidPattern, method.Value.Location, pattern.Pattern));
                    continue;
                }

                if ((pattern.Assembly is not null) && externalScan.MissingAssemblies.Contains(pattern.Assembly))
                {
                    diagnostics.Add(new DiagnosticInfo(Diagnostics.AssemblyNotFound, method.Value.Location, pattern.Assembly));
                    continue;
                }

                if ((pattern.AsType is not null) && pattern.WithInterfaces)
                {
                    diagnostics.Add(new DiagnosticInfo(Diagnostics.ConflictingInterfaceDelegate, pattern.Location ?? method.Value.Location, pattern.Pattern));
                }

                // 空振り検知はパターン単位。別パターンで登録済みの型でも一致は一致として数える
                // No-match detection is per pattern: a type already registered by another pattern still counts as a match.
                var patternMatched = false;

                // ReSharper disable once LoopCanBeConvertedToQuery
                foreach (var candidate in allCandidates)
                {
                    // パターンの走査対象 (自コンパイル or 指定アセンブリ) と候補の出自を一致させる
                    // The candidate origin must match the pattern's scan target (current compilation or the named assembly).
                    if (!String.Equals(candidate.Assembly, pattern.Assembly, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (!regex.IsMatch(candidate.Name))
                    {
                        continue;
                    }

                    if ((pattern.Namespace is not null) &&
                        (candidate.Namespace != pattern.Namespace) &&
                        !candidate.Namespace.StartsWith(pattern.Namespace + ".", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    patternMatched = true;

                    if (!candidate.IsReferable)
                    {
                        diagnostics.Add(new DiagnosticInfo(Diagnostics.CandidateNotReferable, pattern.Location ?? method.Value.Location, candidate.Name));
                        continue;
                    }

                    if (!candidate.Factory.HasPublicConstructor)
                    {
                        diagnostics.Add(new DiagnosticInfo(Diagnostics.CandidateMissingPublicConstructor, pattern.Location ?? method.Value.Location, candidate.Name));
                        continue;
                    }

                    var interfaces = pattern.WithInterfaces && (pattern.AsType is null)
                        ? SelectInterfaces(candidate.Interfaces, ignoreInterfaces, candidate.Factory.ImplementationTypeName, pattern.Location ?? method.Value.Location, diagnostics)
                        : [];
                    registrations.Add(new ConventionRegistrationModel(SelectFactory(candidate.Factory, initializerFactories), pattern.Lifetime, pattern.AsType ?? candidate.Factory.ImplementationType, pattern.AsTypeName, interfaces, interfaces.Count > 0 ? candidate.Scope : pattern.Scope));
                }

                if (!patternMatched)
                {
                    diagnostics.Add(new DiagnosticInfo(Diagnostics.PatternNoMatch, pattern.Location ?? method.Value.Location, pattern.Pattern));
                }
            }

            if (method.Value.Patterns.Count > 1)
            {
                MergeRegistrations(registrations);
            }

            conventionMethods.Add(new ConventionMethodModel(
                method.Value.Namespace,
                method.Value.ClassName,
                method.Value.Signature,
                method.Value.ParameterName,
                new EquatableArray<ConventionRegistrationModel>(registrations)));
        }

        var skippedClasses = HintNameBuilder.FindCollisions(methods.SelectValue(), static x => MakeConventionHintName(x.Namespace, x.ClassName));
        foreach (var (method, other) in skippedClasses.Values)
        {
            diagnostics.Add(new DiagnosticInfo(Diagnostics.HintNameCollision, method.Location, MakeDisplayName(method), MakeDisplayName(other)));
        }

        // コンパイル時診断 (循環 / 未解決 / captive / 曖昧 ctor)
        // Compile-time diagnostics (cycles / unresolved / captive / ambiguous constructors).
        ReportAnalysisDiagnostics(diagnostics, components, sortedCollected, conventionMethods, closedGenerics.DefinitionKeys);

        foreach (var target in generateComponentFactoryTargets)
        {
            diagnostics.AddRange(target.Diagnostics);
        }

        // 値型引数のまま実行時経路に残る使用は NativeAOT で失敗するため BTDI0402 を報告する
        // Usages left on the runtime path with value type arguments fail on NativeAOT, so BTDI0402 is reported for them.
        foreach (var warning in closedGenerics.Warnings)
        {
            diagnostics.Add(new DiagnosticInfo(Diagnostics.ValueTypeRuntimeGeneric, warning.Location, warning.DisplayName));
        }

        var closedFactories = closedGenerics.Factories;
        if (initializerFactories is not null)
        {
            for (var i = 0; i < components.Length; i++)
            {
                if (initializerFactories.TryGetValue(components[i].Factory.ImplementationType, out var factory))
                {
                    components[i] = components[i] with { Factory = factory };
                }
            }

            for (var i = 0; i < sortedCollected.Length; i++)
            {
                if ((sortedCollected[i].Factory is { } collectedFactory) && initializerFactories.TryGetValue(collectedFactory.ImplementationType, out var factory))
                {
                    sortedCollected[i] = sortedCollected[i] with { Factory = factory };
                }
            }

            closedFactories = SelectFactories(closedFactories, initializerFactories);
            factoryTargets = SelectFactories(factoryTargets, initializerFactories);
        }

        return new Result<GenerationModel>(
            new GenerationModel(
                assemblyName,
                new EquatableArray<ComponentModel>(Array.ConvertAll(components, static x => new ComponentModel(x.Factory, x.Lifetime, x.AsType, x.AsTypeName, x.KeyLiteral, x.IsKeyExpression, x.Tracking, x.WithInterfaces, x.Interfaces, x.Scope))),
                new EquatableArray<CollectedModel>(Array.ConvertAll(sortedCollected, static x => new CollectedModel(x.Factory, x.ServiceType, x.ServiceTypeName, x.Lifetime, x.Kind, x.ReflectedMembers))),
                new EquatableArray<ConventionMethodModel>(conventionMethods),
                new EquatableArray<string>(skippedClasses.Keys),
                closedFactories,
                new EquatableArray<FactoryModel>(factoryTargets),
                referencedModules),
            new EquatableArray<DiagnosticInfo>(diagnostics));
    }

    private static void ReverseChainedInvocations(CollectedTargetModel[] models)
    {
        var start = 0;
        while (start < models.Length)
        {
            var end = start + 1;
            while ((end < models.Length) && (models[end].SpanStart == models[start].SpanStart) && (models[end].FilePath == models[start].FilePath))
            {
                end++;
            }

            Array.Reverse(models, start, end - start);
            start = end;
        }
    }

    private static Dictionary<string, FactoryModel>? SelectInitializerFactories(EquatableArray<FactoryModel> targets)
    {
        Dictionary<string, FactoryModel>? factories = null;
        foreach (var target in targets)
        {
            if (target.PostConstruct is not null)
            {
                factories ??= new Dictionary<string, FactoryModel>(StringComparer.Ordinal);
                factories[target.ImplementationType] = target;
            }
        }

        return factories;
    }

    private static FactoryModel SelectFactory(FactoryModel factory, Dictionary<string, FactoryModel>? initializerFactories) =>
        (initializerFactories is not null) && initializerFactories.TryGetValue(factory.ImplementationType, out var target) ? target : factory;

    private static FactoryModel[] SelectFactories(FactoryModel[] factories, Dictionary<string, FactoryModel> initializerFactories) =>
        Array.ConvertAll(factories, x => SelectFactory(x, initializerFactories));

    private static void MergeRegistrations(List<ConventionRegistrationModel> registrations)
    {
        var heads = new Dictionary<string, int>(registrations.Count);
        var nexts = new int[registrations.Count];
        var start = registrations.Count;
        for (var i = registrations.Count - 1; i >= 0; i--)
        {
            var registration = registrations[i];
            var implementationType = registration.Factory.ImplementationType;
            var head = heads.TryGetValue(implementationType, out var value) ? value : -1;
            for (var index = head; index >= 0; index = nexts[index])
            {
                registration = ExcludeRegistered(registration, registrations[index]);
            }

            if ((registration.ServiceType is null) && (registration.Interfaces.Count == 0))
            {
                continue;
            }

            start--;
            registrations[start] = registration;
            nexts[start] = head;
            heads[implementationType] = start;
        }

        registrations.RemoveRange(0, start);
    }

    private static ConventionRegistrationModel ExcludeRegistered(ConventionRegistrationModel registration, ConventionRegistrationModel later)
    {
        var interfaces = new List<TypeNameModel>(registration.Interfaces.Count);
        foreach (var interfaceType in registration.Interfaces)
        {
            if (!IsRegistered(later, interfaceType.Key))
            {
                interfaces.Add(interfaceType);
            }
        }

        return (registration.ServiceType is not null) && IsRegistered(later, registration.ServiceType)
            ? registration with { ServiceType = null, Interfaces = new(interfaces), Lifetime = later.Lifetime }
            : registration with { Interfaces = new(interfaces) };
    }

    private static bool IsRegistered(ConventionRegistrationModel registration, string serviceType)
    {
        if (registration.ServiceType == serviceType)
        {
            return true;
        }

        foreach (var interfaceType in registration.Interfaces)
        {
            if (interfaceType.Key == serviceType)
            {
                return true;
            }
        }

        return false;
    }

    // TODO
    private static void Execute(SourceProductionContext context, GenerationModel input)
    {
        var (assemblyName, components, collected, conventionMethods, skippedClasses, closedGenericFactories, generateComponentFactoryTargets, referencedModules) = input;

        // ---- GeneratedComponents.g.cs (登録メソッド + 生成ファクトリ / registration method + generated factories) ----

        var unkeyedFactories = new List<FactoryModel>();
        var keyedFactories = new List<FactoryModel>();
        var emittedUnkeyed = new HashSet<string>();
        var emittedKeyed = new HashSet<string>();
        var scopedSources = new ScopedSourceMap();

        void AddFactory(FactoryModel factory, bool keyed)
        {
            if (factory.Scope is not null)
            {
                scopedSources.GetSource(factory.Scope).Factories.Add((factory, keyed));
            }
            else
            {
                (keyed ? keyedFactories : unkeyedFactories).Add(factory);
            }
        }

        foreach (var component in components)
        {
            if (component.KeyLiteral is null)
            {
                if (component.Factory.EligibleUnkeyed && emittedUnkeyed.Add(component.Factory.ImplementationType))
                {
                    AddFactory(component.Factory, keyed: false);
                }
            }
            else
            {
                if (component.Factory.EligibleKeyed && emittedKeyed.Add(component.Factory.ImplementationType))
                {
                    AddFactory(component.Factory, keyed: true);
                }
            }
        }

        foreach (var model in collected)
        {
            if (model.Factory is null)
            {
                continue;
            }

            if (model.Kind == CollectedKinds.Keyed)
            {
                if (model.Factory.EligibleKeyed && emittedKeyed.Add(model.Factory.ImplementationType))
                {
                    AddFactory(model.Factory, keyed: true);
                }
            }
            else if (emittedUnkeyed.Add(model.Factory.ImplementationType))
            {
                AddFactory(model.Factory, keyed: false);
            }
        }

        foreach (var method in conventionMethods)
        {
            foreach (var registration in method.Registrations)
            {
                if (registration.Factory.EligibleUnkeyed && emittedUnkeyed.Add(registration.Factory.ImplementationType))
                {
                    AddFactory(registration.Factory, keyed: false);
                }
            }
        }

        // open generic 登録の閉型使用から作られた生成ファクトリ (パイプライン側で解決済み)。実行時は open generic 実現
        // (MakeGenericType → 閉じた実装型) が採用フック (TryGet) で自動的にこれを拾う
        // Generated factories built from closed usages of open generic registrations (resolved on the pipeline side).
        // At runtime the open generic realization (MakeGenericType into the closed implementation) picks them up
        // through the adoption hook (TryGet).
        foreach (var factory in closedGenericFactories)
        {
            if (emittedUnkeyed.Add(factory.ImplementationType))
            {
                AddFactory(factory, keyed: false);
            }
        }

        // [GenerateComponentFactory] 指定分。登録は行わずファクトリのみ (実行時は実装型で採用される)
        // Targets of [GenerateComponentFactory]: factories only, no registration (adopted at runtime by implementation type).
        var generatedInitializers = new List<(string ImplementationType, string PostConstruct)>();
        foreach (var target in generateComponentFactoryTargets)
        {
            if (emittedUnkeyed.Add(target.ImplementationType))
            {
                AddFactory(target, keyed: false);
            }

            // 実行時経路でも同じ初期化が行われるよう、メソッド名をレジストリへ登録する
            // Registers the method name so the runtime path performs the same initialization.
            if (target.PostConstruct is not null)
            {
                generatedInitializers.Add((target.ImplementationType, target.PostConstruct));
            }
        }

        var inlineTargetMap = BuildInlineTargetMap(components, collected, conventionMethods);
        var enumerableModels = BuildEnumerableModels(components, collected, conventionMethods);
        var reflectedMembers = CollectReflectedMembers(assemblyName, components, collected, conventionMethods, generateComponentFactoryTargets);
        if ((components.Count > 0) || (unkeyedFactories.Count > 0) || (keyedFactories.Count > 0) || (enumerableModels.Count > 0) || (referencedModules.Count > 0) || (reflectedMembers is not null))
        {
            EmitGeneratedComponents(context, ToNamespace(assemblyName), components, unkeyedFactories, keyedFactories, enumerableModels, inlineTargetMap, referencedModules, generatedInitializers, reflectedMembers, scopedSources);
        }

        // ---- 規約登録メソッドの本体 / convention registration method bodies ----

        // 同一クラスの複数メソッドは 1 ファイルへまとめる (出力単位はクラス。分けると hintName が衝突する)
        // Methods of the same class go into a single file (the output unit is the class; splitting would collide on hintName).
        foreach (var group in conventionMethods.GroupBy(static x => (x.Namespace, x.ClassName)))
        {
            var hintName = MakeConventionHintName(group.Key.Namespace, group.Key.ClassName);
            if (skippedClasses.Contains(hintName))
            {
                continue;
            }

            EmitConventionClass(context, group.Key.Namespace, group.Key.ClassName, hintName, group.ToList(), scopedSources);
        }

        if (scopedSources.Sources is not null)
        {
            foreach (var pair in scopedSources.Sources)
            {
                EmitScopedSource(context, pair.Key, pair.Value, inlineTargetMap);
            }
        }
    }

    private sealed class ScopedSourceMap
    {
        private Dictionary<string, int>? counts;

        public Dictionary<NameScopeModel, ScopedSource>? Sources { get; private set; }

        public ScopedSource GetSource(NameScopeModel scope)
        {
            Sources ??= [];
            if (!Sources.TryGetValue(scope, out var source))
            {
                counts ??= new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var name = HintNameBuilder.Build(scope.Namespace, scope.ClassName);
                counts.TryGetValue(name, out var count);
                counts[name] = count + 1;

                var suffix = count == 0 ? "Generated" : "Generated" + (count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                source = new ScopedSource(scope.ClassName + "__" + suffix, HintNameBuilder.Build(scope.Namespace, scope.ClassName, suffix));
                Sources[scope] = source;
            }

            return source;
        }
    }

    private sealed class ScopedSource
    {
        public string ClassName { get; }

        public string HintName { get; }

        public List<(FactoryModel Factory, bool Keyed)> Factories { get; } = [];

        public List<ComponentModel> Components { get; } = [];

        public List<ConventionRegistrationModel> Registrations { get; } = [];

        public ScopedSource(string className, string hintName)
        {
            ClassName = className;
            HintName = hintName;
        }
    }

    private static List<ReflectedMemberModel>? CollectReflectedMembers(
        string assemblyName,
        EquatableArray<ComponentModel> components,
        EquatableArray<CollectedModel> collected,
        EquatableArray<ConventionMethodModel> conventionMethods,
        EquatableArray<FactoryModel> generateComponentFactoryTargets)
    {
        List<ReflectedMemberModel>? members = null;
        HashSet<ReflectedMemberModel>? added = null;

        void Append(EquatableArray<ReflectedMemberModel> values)
        {
            foreach (var value in values)
            {
                AppendMember(value);
            }
        }

        void AppendMember(ReflectedMemberModel member)
        {
            if ((added ??= []).Add(member))
            {
                (members ??= []).Add(member);
            }
        }

        void AppendFactory(FactoryModel factory)
        {
            Append(factory.ReflectedMembers);

            if (!factory.HasReflectedMember)
            {
                return;
            }

            var typeName = factory.ImplementationType.Substring("global::".Length);
            foreach (var property in factory.InjectProperties)
            {
                AppendDeclared(factory, typeName, property.Name);
            }

            if ((factory.PostConstruct is not null) && !factory.InvalidPostConstruct)
            {
                AppendDeclared(factory, typeName, factory.PostConstruct + "()");
            }
        }

        void AppendDeclared(FactoryModel factory, string typeName, string signature)
        {
            foreach (var member in factory.ReflectedMembers)
            {
                if (member.Signature == signature)
                {
                    return;
                }
            }

            AppendMember(new ReflectedMemberModel(signature, typeName, assemblyName));
        }

        foreach (var component in components)
        {
            AppendFactory(component.Factory);
        }

        foreach (var model in collected)
        {
            if (model.Factory is not null)
            {
                AppendFactory(model.Factory);
            }

            Append(model.ReflectedMembers);
        }

        foreach (var method in conventionMethods)
        {
            foreach (var registration in method.Registrations)
            {
                AppendFactory(registration.Factory);
            }
        }

        foreach (var target in generateComponentFactoryTargets)
        {
            AppendFactory(target);
        }

        return members;
    }

    // 生成 enumerable ファクトリの対象: 同一サービス型へ 2 件以上、全登録が direct (Add<S, I> 形式) かつ
    // transient のインライン展開適格 (非 disposable・[Inject] なし・初期化なし)。順序は出力順 = RegisterComponents 相当。
    // 実行時の構成差 (追加・差し替え・順序) は EnumerableElementsMatch が検出してフォールバックする
    // Targets for generated enumerable factories: two or more registrations for the same service type, all direct
    // (Add<S, I> style) transients eligible for inline expansion (no disposable/[Inject]/initializer). Order follows
    // the emission order (equivalent to RegisterComponents); runtime composition differences fall back via EnumerableElementsMatch.
    // ReSharper disable ParameterTypeCanBeEnumerable.Local
    // TODO
    private static List<(string ElementServiceType, string ElementServiceTypeName, List<FactoryModel> Elements)> BuildEnumerableModels(
        ComponentModel[] components,
        CollectedModel[] collected,
        ConventionMethodModel[] conventionMethods)
    {
        var lists = new Dictionary<string, List<(FactoryModel? Factory, string? Lifetime)>>(StringComparer.Ordinal);
        var order = new List<(string Key, string? Name)>();

        void Append(string service, string? serviceName, FactoryModel? factory, string? lifetime)
        {
            if (!lists.TryGetValue(service, out var list))
            {
                list = [];
                lists[service] = list;
                order.Add((service, serviceName));
            }

            list.Add((factory, lifetime));
        }

        foreach (var component in components)
        {
            if (component.KeyLiteral is not null)
            {
                continue;
            }

            if (component.AsType is not null)
            {
                Append(component.AsType, component.Scope is null ? component.AsTypeName : null, component.Factory, component.Lifetime);
            }
            else
            {
                Append(component.Factory.ImplementationType, component.Factory.ImplementationTypeName, component.Factory, component.Lifetime);
                if (component.WithInterfaces)
                {
                    foreach (var interfaceType in component.Interfaces)
                    {
                        Append(interfaceType.Key, interfaceType.Name, null, component.Lifetime);   // フォワーディングは検証不能 / forwarding cannot be identity-validated
                    }
                }
            }
        }

        foreach (var model in collected)
        {
            if (model.Kind is CollectedKinds.Keyed or CollectedKinds.ActivationOnly or CollectedKinds.AnalysisOnly)
            {
                continue;   // ActivationOnly は登録ではないため enumerable の前提に影響しない / ActivationOnly is not a registration and never affects enumerable assumptions
            }

            if ((model.Kind == CollectedKinds.FactoryOnly) || (model.Factory is null))
            {
                // TryAddEnumerable は実行時の重複排除で構成が構文順と一致しない可能性があるため、
                // null factory (検証不能要素) として enumerable 生成を不成立にする
                // TryAddEnumerable composition can differ from syntax order due to runtime de-duplication, so a null
                // factory (an unverifiable element) disqualifies enumerable generation for the service.
                Append(model.ServiceType, model.ServiceTypeName, null, model.Lifetime);
                continue;
            }

            Append(model.ServiceType, model.ServiceTypeName, model.Factory, model.Lifetime);
        }

        foreach (var method in conventionMethods)
        {
            foreach (var registration in method.Registrations)
            {
                if (registration.ServiceType is not null)
                {
                    Append(registration.ServiceType, registration.Scope is null ? registration.AsTypeName ?? registration.Factory.ImplementationTypeName : null, registration.Factory, registration.Lifetime);
                }

                foreach (var interfaceType in registration.Interfaces)
                {
                    Append(interfaceType.Key, interfaceType.Name, null, registration.Lifetime);
                }
            }
        }

        var models = new List<(string, string, List<FactoryModel>)>();
        foreach (var (service, serviceName) in order)
        {
            var list = lists[service];
            if ((list.Count < 2) || (serviceName is null))
            {
                continue;
            }

            var eligible = true;
            var elements = new List<FactoryModel>(list.Count);
            foreach (var (factory, lifetime) in list)
            {
                if ((factory is null) ||
                    (lifetime != "Transient") ||
                    !factory.EligibleUnkeyed ||
                    (factory.Scope is not null) ||
                    (factory.InjectProperties.Count > 0) ||
                    factory.Disposable ||
                    factory.HasInitializer)
                {
                    eligible = false;
                    break;
                }

                elements.Add(factory);
            }

            if (eligible)
            {
                models.Add((service, serviceName, elements));
            }
        }

        return models;
    }
    // ReSharper restore ParameterTypeCanBeEnumerable.Local

    // TODO
    private static ClosedGenericScanResult DiscoverClosedGenericFactories(
        ImmutableArray<OpenGenericModel> openGenerics,
        ImmutableArray<ClosedGenericUsageModel> usages,
        Compilation compilation,
        CancellationToken token)
    {
        var factories = new List<FactoryModel>();
        var warnings = new List<ClosedGenericWarningModel>();

        // 定義キー → 実装 (同一キーの再登録は後勝ち: 実行時の last-wins と一致)。キー集合は使用が無くても
        // BTDI0301 の解決可能性判定に使うため常に返す
        // Definition key -> implementation (re-registrations are last-wins, matching runtime behavior). The key set
        // is always returned because BTDI0301 resolvability checks need it even without usages.
        var registrations = new Dictionary<string, OpenGenericModel>(StringComparer.Ordinal);
        foreach (var model in openGenerics.OrderBy(static x => x.FilePath, StringComparer.Ordinal).ThenBy(static x => x.SpanStart))
        {
            if (!registrations.TryGetValue(model.ServiceDefinitionKey, out var existing) ||
                (!model.IsTryAdd && (existing.IsTryAdd || (existing.SpanStart != model.SpanStart) || (existing.FilePath != model.FilePath))))
            {
                registrations[model.ServiceDefinitionKey] = model;
            }
        }

        var definitionKeys = new EquatableArray<string>(registrations.Keys.OrderBy(static x => x, StringComparer.Ordinal));
        if (openGenerics.IsEmpty || usages.IsEmpty)
        {
            return new ClosedGenericScanResult(new EquatableArray<FactoryModel>([]), new EquatableArray<ClosedGenericWarningModel>([]), definitionKeys);
        }

        var names = new HashSet<(string Name, int Arity)>(registrations.Values.Select(static x => (x.ServiceName, (int)x.ServiceArity)));
        var trees = new Dictionary<string, SyntaxTree>(StringComparer.Ordinal);
        foreach (var tree in compilation.SyntaxTrees)
        {
            if (!trees.ContainsKey(tree.FilePath))
            {
                trees.Add(tree.FilePath, tree);
            }
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var warned = new HashSet<string>(StringComparer.Ordinal);
        SemanticModel? semanticModel = null;
        SemanticModel SelectSemanticModel(SyntaxTree tree) =>
            semanticModel?.SyntaxTree == tree ? semanticModel : semanticModel = compilation.GetSemanticModel(tree);

        foreach (var usage in usages.OrderBy(static x => x.FilePath, StringComparer.Ordinal).ThenBy(static x => x.SpanStart))
        {
            token.ThrowIfCancellationRequested();

            if (!names.Contains((usage.Name, usage.Arity)) ||
                !trees.TryGetValue(usage.FilePath, out var tree) ||
                (tree.GetRoot(token) is not { } root) ||
                (usage.SpanStart + usage.SpanLength > root.FullSpan.End) ||
                (root.FindNode(new TextSpan(usage.SpanStart, usage.SpanLength), getInnermostNodeForTie: true) is not TypeSyntax typeSyntax) ||
                (SelectSemanticModel(tree).GetTypeInfo(typeSyntax, token).Type is not INamedTypeSymbol { IsGenericType: true, IsUnboundGenericType: false } closed) ||
                !registrations.TryGetValue(DefinitionKey(closed), out var registration))
            {
                continue;
            }

            var typeArguments = closed.TypeArguments;
            if (typeArguments.Any(static x => ContainsTypeParameter(x) || ContainsMissingType(x)))
            {
                continue;
            }

            // 値型引数のまま生成できない使用は NativeAOT の実行時経路で失敗するため警告対象
            // Usages that cannot be generated and carry value type arguments fail on the NativeAOT runtime path, so they are warned about.
            var hasValueTypeArgument = typeArguments.Any(static x => x.IsValueType);
            void Warn(string displayName)
            {
                if (hasValueTypeArgument && warned.Add(displayName))
                {
                    warnings.Add(new ClosedGenericWarningModel(displayName, LocationInfo.CreateFrom(typeSyntax.Parent ?? typeSyntax)));
                }
            }

            var definition = compilation.GetTypeByMetadataName(registration.ImplementationMetadataName);
            if ((definition is null) || (definition.Arity != typeArguments.Length))
            {
                Warn(registration.ServiceDefinitionKey);
                continue;
            }

            if (HasConstraint(definition, token) && !SatisfiesConstraints(definition, typeArguments, compilation, out var isRuntimeOnly))
            {
                if (isRuntimeOnly)
                {
                    Warn(ToName(definition.Construct([.. typeArguments])));
                }

                continue;
            }

            var closedImplementation = definition.Construct([.. typeArguments]);
            var displayName = ToName(closedImplementation);
            if (seen.Contains(ToKey(closedImplementation)))
            {
                continue;
            }

            if (!IsReferable(closedImplementation, compilation))
            {
                Warn(displayName);
                continue;
            }

            var factory = CreateFactoryModel(closedImplementation, compilation);
            if (!factory.EligibleUnkeyed)
            {
                Warn(displayName);
                continue;
            }

            if (seen.Add(factory.ImplementationType))
            {
                factories.Add(factory);
            }
        }

        return new ClosedGenericScanResult(
            new EquatableArray<FactoryModel>(factories),
            new EquatableArray<ClosedGenericWarningModel>(warnings),
            definitionKeys);
    }

    private static bool HasConstraint(INamedTypeSymbol definition, CancellationToken token)
    {
        var references = definition.DeclaringSyntaxReferences;
        foreach (var reference in references)
        {
            if (reference.GetSyntax(token) is TypeDeclarationSyntax { ConstraintClauses.Count: > 0 })
            {
                return true;
            }
        }

        return references.IsEmpty;
    }

    private static bool SatisfiesConstraints(INamedTypeSymbol definition, ImmutableArray<ITypeSymbol> arguments, Compilation compilation, out bool isRuntimeOnly)
    {
        isRuntimeOnly = false;
        for (var i = 0; i < arguments.Length; i++)
        {
            var parameter = definition.TypeParameters[i];
            var argument = arguments[i];
            var isNullable = argument.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
            if ((parameter.HasReferenceTypeConstraint && !argument.IsReferenceType) ||
                (parameter.HasValueTypeConstraint && (!argument.IsValueType || isNullable)))
            {
                isRuntimeOnly = false;
                return false;
            }

            if ((parameter.HasUnmanagedTypeConstraint && !argument.IsUnmanagedType) ||
                (parameter.HasConstructorConstraint && !HasPublicParameterlessConstructor(argument)))
            {
                isRuntimeOnly = argument.IsValueType;
                if (!isRuntimeOnly)
                {
                    return false;
                }
            }

            foreach (var constraintType in parameter.ConstraintTypes)
            {
                if (ContainsMissingType(constraintType))
                {
                    isRuntimeOnly |= !SymbolEqualityComparer.Default.Equals(definition.ContainingAssembly, compilation.Assembly);
                    continue;
                }

                var target = SubstituteTypeParameters(constraintType, arguments, compilation);
                var conversion = compilation.ClassifyConversion(argument, target);
                if (!conversion.IsIdentity &&
                    !(conversion.IsImplicit && (conversion.IsReference || (conversion.IsBoxing && !(isNullable && (target.TypeKind == TypeKind.Interface))))) &&
                    !CanBeExtended(argument, target))
                {
                    isRuntimeOnly = false;
                    return false;
                }
            }
        }

        return !isRuntimeOnly;
    }

    private static bool CanBeExtended(ITypeSymbol type, ITypeSymbol target)
    {
        for (var current = type as INamedTypeSymbol; current is not null; current = current.BaseType)
        {
            if ((current.TypeKind == TypeKind.Error) ||
                (((target.TypeKind == TypeKind.Interface) || (current is { TypeKind: TypeKind.Class, BaseType.SpecialType: SpecialType.System_Object })) && IsPartial(current)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasPublicParameterlessConstructor(ITypeSymbol type)
    {
        if ((type is not INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct, SpecialType: SpecialType.None, IsAbstract: false } symbol) || symbol.IsTupleType)
        {
            return type.IsValueType || (type.SpecialType == SpecialType.System_Object);
        }

        var constructor = symbol.InstanceConstructors.FirstOrDefault(static x => x.Parameters.IsEmpty && (x.DeclaredAccessibility == Accessibility.Public));
        return ((constructor is not null) || symbol.IsValueType) &&
               ((constructor?.HasAttribute(SetsRequiredMembersAttributeName) ?? false) || !HasRequiredMemberOtherThan(symbol, []));
    }

    private static ITypeSymbol SubstituteTypeParameters(ITypeSymbol type, ImmutableArray<ITypeSymbol> arguments, Compilation compilation)
    {
        switch (type)
        {
            case ITypeParameterSymbol parameter:
                return arguments[parameter.Ordinal];
            case IArrayTypeSymbol array:
                return compilation.CreateArrayTypeSymbol(SubstituteTypeParameters(array.ElementType, arguments, compilation), array.Rank);
            case INamedTypeSymbol symbol when ContainsTypeParameter(symbol):
                var definition = symbol.ContainingType is { } containingType
                    ? ((INamedTypeSymbol)SubstituteTypeParameters(containingType, arguments, compilation)).GetTypeMembers(symbol.Name, symbol.Arity)[0]
                    : symbol.OriginalDefinition;
                return symbol.Arity > 0
                    ? definition.Construct([.. symbol.TypeArguments.Select(x => SubstituteTypeParameters(x, arguments, compilation))])
                    : definition;
            default:
                return type;
        }
    }

    // ------------------------------------------------------------
    // Diagnostics (compile-time analysis / コンパイル時解析)
    // ------------------------------------------------------------

    // 表示名 "global::Ns.IRepo<Foo, Bar>" が open generic 登録の閉型かを定義キーで判定する
    // Determines from the definition keys whether a display name like "global::Ns.IRepo<Foo, Bar>" is a closed form of an open generic registration.
    // TODO
    private static bool IsOpenGenericClosedForm(string typeName, HashSet<string> openGenericKeys)
    {
        if (openGenericKeys.Count == 0)
        {
            return false;
        }

        var start = typeName.IndexOf('<');
        if ((start < 0) || !typeName.EndsWith(">", StringComparison.Ordinal))
        {
            return false;
        }

        var arity = 1;
        var depth = 0;
        for (var i = start + 1; i < typeName.Length - 1; i++)
        {
            var c = typeName[i];
            if (c == '<')
            {
                depth++;
            }
            else if (c == '>')
            {
                depth--;
            }
            else if ((c == ',') && (depth == 0))
            {
                arity++;
            }
        }

        return openGenericKeys.Contains(typeName.Substring(0, start) + "`" + arity.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    // ReSharper disable ParameterTypeCanBeEnumerable.Local
    // TODO
    private static void ReportAnalysisDiagnostics(
        List<DiagnosticInfo> diagnostics,
        ComponentTargetModel[] components,
        CollectedTargetModel[] collected,
        List<ConventionMethodModel> conventionMethods,
        EquatableArray<string> openGenericDefinitionKeys)
    {
        var openGenericKeys = new HashSet<string>(openGenericDefinitionKeys, StringComparer.Ordinal);

        // 登録マップ: サービス型 → (実装型, lifetime)。登録順で last-wins
        // Registration map: service type -> (implementation type, lifetime). Last registration wins.
        var serviceMap = new Dictionary<string, (string Impl, string? Lifetime)>(StringComparer.Ordinal);
        var nodes = new Dictionary<string, (FactoryModel Factory, string Lifetime, LocationInfo? Location)>(StringComparer.Ordinal);
        HashSet<string>? replacedTypes = null;

        foreach (var component in components)
        {
            if (component.KeyLiteral is not null)
            {
                continue;   // keyed は解析対象外 / keyed registrations are not analyzed
            }

            var impl = component.Factory.ImplementationType;
            if (component.AsType is not null)
            {
                serviceMap[component.AsType] = (impl, component.Lifetime);
            }
            else
            {
                serviceMap[impl] = (impl, component.Lifetime);
                if (component.WithInterfaces)
                {
                    foreach (var interfaceType in component.Interfaces)
                    {
                        serviceMap[interfaceType.Key] = (impl, component.Lifetime);
                    }
                }
            }

            if (!nodes.ContainsKey(impl))
            {
                nodes[impl] = (component.Factory, component.Lifetime, component.Location);
            }
        }

        foreach (var model in collected)
        {
            if (model.Kind is CollectedKinds.ActivationOnly or CollectedKinds.Keyed)
            {
                continue;   // 登録ではない / keyed は非 keyed 解決に影響しないため解析対象外 / not a registration, or keyed (never affects non-keyed resolution)
            }

            if (!model.IsTryAdd)
            {
                serviceMap[model.ServiceType] = (model.Factory?.ImplementationType ?? string.Empty, model.Lifetime);
                if (model.Kind == CollectedKinds.AnalysisOnly)
                {
                    replacedTypes ??= new HashSet<string>(StringComparer.Ordinal);
                    replacedTypes.Add(model.ServiceType);
                }
            }

            if ((model.Factory is not null) && !nodes.ContainsKey(model.Factory.ImplementationType))
            {
                nodes[model.Factory.ImplementationType] = (model.Factory, model.Lifetime ?? "Transient", null);
            }
        }

        foreach (var method in conventionMethods)
        {
            foreach (var registration in method.Registrations)
            {
                var impl = registration.Factory.ImplementationType;
                if ((registration.ServiceType is not null) && (replacedTypes?.Contains(registration.ServiceType) != true))
                {
                    serviceMap[registration.ServiceType] = (impl, registration.Lifetime);
                }

                foreach (var interfaceType in registration.Interfaces)
                {
                    if (replacedTypes?.Contains(interfaceType.Key) != true)
                    {
                        serviceMap[interfaceType.Key] = (impl, registration.Lifetime);
                    }
                }

                if (!nodes.ContainsKey(impl))
                {
                    nodes[impl] = (registration.Factory, registration.Lifetime, null);
                }
            }
        }

        foreach (var model in collected)
        {
            if (model.IsTryAdd && (model.Kind != CollectedKinds.Keyed) && !serviceMap.ContainsKey(model.ServiceType))
            {
                serviceMap[model.ServiceType] = (model.Factory?.ImplementationType ?? string.Empty, model.Lifetime);
            }
        }

        // 依存列挙 (非 keyed のみ)
        // Dependency enumeration (non-keyed only).
        static IEnumerable<(string Key, string Name, bool InCompilation, bool Optional)> Dependencies(FactoryModel factory)
        {
            foreach (var parameter in factory.Parameters)
            {
                if (parameter.Kind == DependencyKinds.Service)
                {
                    yield return (parameter.ServiceType, parameter.ServiceTypeName, parameter.InCompilation, parameter.HasDefaultValue);
                }
            }

            foreach (var property in factory.InjectProperties)
            {
                if (property.Kind == DependencyKinds.Service)
                {
                    yield return (property.ServiceType, property.ServiceTypeName, property.InCompilation, false);
                }
            }
        }

        static string Display(string typeName) => typeName.StartsWith("global::", StringComparison.Ordinal) ? typeName.Substring(8) : typeName;

        // BTDI0301 (未解決) / BTDI0302 (captive) / BTDI0201 (曖昧 ctor) — 属性コンポーネント起点
        // BTDI0301 (unresolved) / BTDI0302 (captive) / BTDI0201 (ambiguous ctor) reported from attribute components.
        foreach (var component in components)
        {
            var componentName = Display(component.Factory.ImplementationTypeName);
            if (component.Factory.AmbiguousConstructor)
            {
                diagnostics.Add(new DiagnosticInfo(Diagnostics.AmbiguousConstructor, component.Location, componentName));
            }

            if (component.Factory.InvalidPostConstruct)
            {
                diagnostics.Add(new DiagnosticInfo(Diagnostics.InvalidPostConstruct, component.Location, component.Factory.PostConstruct!, componentName));
            }

            if (component.Factory.ConflictingPostConstruct)
            {
                diagnostics.Add(new DiagnosticInfo(Diagnostics.ConflictingPostConstruct, component.Location, componentName));
            }

            foreach (var property in component.Factory.InvalidInjectProperties)
            {
                diagnostics.Add(new DiagnosticInfo(Diagnostics.InvalidInjectProperty, component.Location, property, componentName));
            }

            if ((component.AsType is not null) && component.WithInterfaces)
            {
                diagnostics.Add(new DiagnosticInfo(Diagnostics.ConflictingInterfaceDelegate, component.Location, componentName));
            }

            if (component.KeyLiteral is not null)
            {
                continue;
            }

            foreach (var (typeName, dependencyName, inCompilation, optional) in Dependencies(component.Factory))
            {
                if (serviceMap.TryGetValue(typeName, out var target))
                {
                    if ((component.Lifetime == "Singleton") && (target.Lifetime == "Scoped"))
                    {
                        diagnostics.Add(new DiagnosticInfo(Diagnostics.CaptiveDependency, component.Location, componentName, Display(dependencyName)));
                    }
                }
                else if (inCompilation &&
                    !optional &&
                    !typeName.StartsWith("global::System.", StringComparison.Ordinal) &&
                    !IsOpenGenericClosedForm(typeName, openGenericKeys))
                {
                    // コンパイル対象アセンブリ内の型で、コンパイル時に見える登録に無いもののみ警告
                    // (実行時登録は見えないため Warning。open generic 登録の閉型は解決可能なので除外)
                    // Warns only for types inside the compiling assembly missing from compile-time visible registrations
                    // (runtime registrations are invisible, hence Warning; closed forms of open generic registrations resolve, so they are exempt).
                    diagnostics.Add(new DiagnosticInfo(Diagnostics.UnresolvedDependency, component.Location, Display(dependencyName), componentName));
                }
            }
        }

        // BTDI0303 (循環) — 生成対象ノード全体で DFS
        // BTDI0303 (cycles) — DFS over all generation target nodes.
        var state = new Dictionary<string, int>(StringComparer.Ordinal);   // 0=未訪問 1=探索中 2=完了 / 0=unvisited 1=visiting 2=done
        var reported = new HashSet<string>(StringComparer.Ordinal);
        var stack = new List<string>();
        foreach (var node in nodes.Keys)
        {
            if (!state.TryGetValue(node, out var value) || (value == 0))
            {
                Visit(node);
            }
        }

        void Visit(string impl)
        {
            state[impl] = 1;
            stack.Add(impl);

            if (nodes.TryGetValue(impl, out var node))
            {
                foreach (var (typeName, _, _, _) in Dependencies(node.Factory))
                {
                    if (!serviceMap.TryGetValue(typeName, out var target) || !nodes.ContainsKey(target.Impl))
                    {
                        continue;
                    }

                    if (state.TryGetValue(target.Impl, out var targetState) && (targetState == 1))
                    {
                        // 循環検出 / cycle detected
                        var start = stack.IndexOf(target.Impl);
                        var chain = String.Join(" -> ", stack.Skip(start).Concat([target.Impl]).Select(x => Display(nodes.TryGetValue(x, out var chained) ? chained.Factory.ImplementationTypeName : x)));
                        if (reported.Add(chain))
                        {
                            diagnostics.Add(new DiagnosticInfo(Diagnostics.CircularDependency, node.Location, chain));
                        }
                    }
                    else if (!state.TryGetValue(target.Impl, out var visited) || (visited == 0))
                    {
                        Visit(target.Impl);
                    }
                }
            }

            stack.RemoveAt(stack.Count - 1);
            state[impl] = 2;
        }
    }
    // ReSharper restore ParameterTypeCanBeEnumerable.Local

    // ------------------------------------------------------------
    // Inline expansion (transient 依存のリテラル new 展開 / literal new expansion of transient dependencies)
    // ------------------------------------------------------------

    // 非 keyed サービス型 → インライン展開先ファクトリ。
    // 展開してよいのは「コンパイル時登録が一意 (登録間の不一致がない) な direct 登録 (Add<S, I> 形式)」かつ
    // 「transient・生成ファクトリ適格・[Inject] プロパティなし・IDisposable/IAsyncDisposable 非実装」のみ。
    // それ以外は従来どおり provider.GetRequiredService<T>() を出力する。
    // 実行時登録との最終整合はランタイム側 (ServiceRegistry.InlinedDependenciesMatch) が検証し、
    // 不成立なら互換経路へフォールバックする
    // Non-keyed service type -> inline expansion target factory. Expansion is allowed only for direct
    // (Add<S, I> style) registrations that are unambiguous at compile time, and whose target is transient,
    // eligible for a generated factory, has no [Inject] properties and does not implement
    // IDisposable/IAsyncDisposable. Everything else keeps emitting provider.GetRequiredService<T>().
    // Final consistency against runtime registrations is validated by ServiceRegistry.InlinedDependenciesMatch,
    // falling back to the runtime path on mismatch.
    // TODO
    private sealed class InlineTargetMap
    {
        private readonly Dictionary<string, FactoryModel> targets;

        // 一意な direct Singleton 登録 (サービス型 → 実装型)。依存配列渡しの対象
        // Unambiguous direct singleton registrations (service type -> implementation type), eligible for the dependency array.
        private readonly Dictionary<string, string> singletonTargets;

        public InlineTargetMap(Dictionary<string, FactoryModel> targets, Dictionary<string, string> singletonTargets)
        {
            this.targets = targets;
            this.singletonTargets = singletonTargets;
        }

        public FactoryModel? GetTarget(string serviceTypeName) =>
            targets.TryGetValue(serviceTypeName, out var factory) ? factory : null;

        public string? GetSingletonTarget(string serviceTypeName) =>
            singletonTargets.TryGetValue(serviceTypeName, out var implementation) ? implementation : null;
    }

    // サービス依存の展開計画。Parameters の null 要素は GetRequiredService 経由で解決する
    // Expansion plan for a service dependency. Null elements in Parameters resolve through GetRequiredService.
    private sealed record InlineNode(string ServiceType, FactoryModel Factory, InlineNode?[] Parameters);

    // ReSharper disable ParameterTypeCanBeEnumerable.Local
    // TODO
    private static InlineTargetMap BuildInlineTargetMap(
        ComponentModel[] components,
        CollectedModel[] collected,
        ConventionMethodModel[] conventionMethods)
    {
        var factories = new Dictionary<string, FactoryModel>(StringComparer.Ordinal);
        var candidates = new Dictionary<string, (string Impl, string Lifetime, bool Direct)>(StringComparer.Ordinal);
        var conflicted = new HashSet<string>(StringComparer.Ordinal);

        void Add(string service, string impl, string lifetime, bool direct)
        {
            if (candidates.TryGetValue(service, out var existing))
            {
                if ((existing.Impl != impl) || (existing.Lifetime != lifetime) || (existing.Direct != direct))
                {
                    conflicted.Add(service);
                }
            }
            else
            {
                candidates[service] = (impl, lifetime, direct);
            }
        }

        // 属性コンポーネント (RegisterComponents の登録形と一致させる)
        // Attribute components (kept consistent with the registration shape of RegisterComponents).
        foreach (var component in components)
        {
            if (component.KeyLiteral is not null)
            {
                continue;   // keyed 登録は非 keyed 解決に影響しない / keyed registrations do not affect non-keyed resolution
            }

            var impl = component.Factory.ImplementationType;
            factories[impl] = component.Factory;
            if (component.AsType is not null)
            {
                Add(component.AsType, impl, component.Lifetime, direct: true);
            }
            else
            {
                Add(impl, impl, component.Lifetime, direct: true);
                if (component.WithInterfaces)
                {
                    foreach (var interfaceType in component.Interfaces)
                    {
                        Add(interfaceType.Key, impl, component.Lifetime, direct: false);   // フォワーディングファクトリ登録 / forwarding factory registration
                    }
                }
            }
        }

        // Add* 呼び出し収集。Direct のみ前提に参加し、TryAddEnumerable (FactoryOnly) は同一サービスの
        // 単独前提を成立させないよう非 direct として毒化する。keyed は非 keyed 解決に影響しない
        // Add* invocation collection. Only Direct entries join the assumptions; TryAddEnumerable (FactoryOnly)
        // poisons the service as non-direct so no single-registration assumption survives. Keyed entries do not
        // affect non-keyed resolution.
        foreach (var model in collected)
        {
            if (model.Kind is CollectedKinds.Keyed or CollectedKinds.ActivationOnly or CollectedKinds.AnalysisOnly)
            {
                continue;   // ActivationOnly は登録ではないためインライン前提に影響しない / ActivationOnly is not a registration and never affects inline assumptions
            }

            if ((model.Kind == CollectedKinds.FactoryOnly) || (model.Factory is null))
            {
                Add(model.ServiceType, model.Factory?.ImplementationType ?? string.Empty, model.Lifetime ?? string.Empty, direct: false);
                continue;
            }

            factories[model.Factory.ImplementationType] = model.Factory;
            Add(model.ServiceType, model.Factory.ImplementationType, model.Lifetime ?? string.Empty, direct: true);
        }

        // 規約登録 (EmitConventionMethod の登録形と一致させる)
        // Convention registrations (kept consistent with the shape emitted by EmitConventionMethod).
        foreach (var method in conventionMethods)
        {
            foreach (var registration in method.Registrations)
            {
                var impl = registration.Factory.ImplementationType;
                factories[impl] = registration.Factory;
                if (registration.ServiceType is not null)
                {
                    Add(registration.ServiceType, impl, registration.Lifetime, direct: true);
                }

                foreach (var interfaceType in registration.Interfaces)
                {
                    Add(interfaceType.Key, impl, registration.Lifetime, direct: false);
                }
            }
        }

        var targets = new Dictionary<string, FactoryModel>(StringComparer.Ordinal);
        var singletonTargets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in candidates)
        {
            if (conflicted.Contains(pair.Key) || !pair.Value.Direct)
            {
                continue;
            }

            if (!factories.TryGetValue(pair.Value.Impl, out var factory) || !factory.EligibleUnkeyed)
            {
                continue;
            }

            // Singleton: 依存配列渡しの対象 (disposal/初期化/[Inject] は実装側の accessor が担うため制限なし)
            // Singletons are dependency-array candidates (disposal/initialization/[Inject] are handled by the dependency's own accessor).
            if (pair.Value.Lifetime == "Singleton")
            {
                singletonTargets[pair.Key] = pair.Value.Impl;
                continue;
            }

            // Transient: リテラル new 展開の対象 (従来条件)
            // Transients are literal-new candidates (existing conditions).
            if ((pair.Value.Lifetime == "Transient") &&
                (factory.Scope is null) &&
                (factory.InjectProperties.Count == 0) &&
                !factory.Disposable &&
                !factory.HasInitializer)
            {
                targets[pair.Key] = factory;
            }
        }

        return new InlineTargetMap(targets, singletonTargets);
    }
    // ReSharper restore ParameterTypeCanBeEnumerable.Local

    // TODO
    private static InlineNode? TryCreateInlineNode(string serviceTypeName, InlineTargetMap map, List<string> stack)
    {
        var factory = map.GetTarget(serviceTypeName);
        if ((factory is null) || stack.Contains(factory.ImplementationType))
        {
            return null;   // 展開不可 or 循環 / not expandable or cyclic (cycles themselves are reported separately via BTDI0303)
        }

        stack.Add(factory.ImplementationType);
        var parameters = new InlineNode?[factory.Parameters.Count];
        for (var i = 0; i < factory.Parameters.Count; i++)
        {
            if (factory.Parameters[i].Kind == DependencyKinds.Service)
            {
                parameters[i] = TryCreateInlineNode(factory.Parameters[i].ServiceType, map, stack);
            }
        }

        stack.RemoveAt(stack.Count - 1);
        return new InlineNode(serviceTypeName, factory, parameters);
    }

    // ------------------------------------------------------------
    // Emit
    // ------------------------------------------------------------

    // Assembly 指定つき規約パターンの要求抽出。メソッド属性のみが入力なので、属性が変わらない限り値は安定
    // Extraction of assembly-scoped convention requests. Only method attributes feed this, so the value stays stable
    // unless the attributes change.
    // TODO
    private static EquatableArray<ExternalRequest> CollectExternalRequests(ImmutableArray<Result<MethodModel>> methods)
    {
        var requests = new List<ExternalRequest>();
        foreach (var method in methods)
        {
            if (!method.HasValue)
            {
                continue;
            }

            foreach (var pattern in method.Value.Patterns)
            {
                if (pattern.Assembly is null)
                {
                    continue;
                }

                var request = new ExternalRequest(pattern.Assembly, pattern.Pattern, pattern.Namespace, pattern.WithInterfaces && (pattern.AsType is null));
                if (!requests.Contains(request))
                {
                    requests.Add(request);
                }
            }
        }

        requests.Sort(static (x, y) =>
        {
            var result = String.CompareOrdinal(x.Assembly, y.Assembly);
            if (result != 0)
            {
                return result;
            }

            result = String.CompareOrdinal(x.Pattern, y.Pattern);
            return result != 0 ? result : String.CompareOrdinal(x.Namespace, y.Namespace);
        });
        return new(requests);
    }

    // 外部アセンブリの候補走査。要求されたアセンブリだけを歩き、名前と名前空間で絞ってから
    // FactoryModel を構築する (シンボル解析は一致した型のみ)。不正な正規表現はここでは無視し、
    // 診断は Analyze 側の BTDI0006 が報告する
    // Candidate scan of external assemblies. Only requested assemblies are walked, and names and namespaces are
    // filtered before FactoryModel construction (symbol analysis touches matched types only). Invalid regexes are
    // ignored here; BTDI0006 in Analyze reports them.
    // TODO
    private static ExternalScanResult CollectExternalCandidates(EquatableArray<ExternalRequest> requests, Compilation compilation, CancellationToken token)
    {
        if (requests.Count == 0)
        {
            return new ExternalScanResult(new EquatableArray<CandidateModel>([]), new EquatableArray<string>([]));
        }

        var requestMap = new Dictionary<string, List<(Regex Regex, string? Namespace, bool WithInterfaces)>>(StringComparer.Ordinal);
        foreach (var request in requests)
        {
            Regex regex;
            try
            {
                regex = new Regex(request.Pattern);
            }
            catch (ArgumentException)
            {
                continue;
            }

            if (!requestMap.TryGetValue(request.Assembly, out var list))
            {
                list = [];
                requestMap[request.Assembly] = list;
            }

            list.Add((regex, request.Namespace, request.WithInterfaces));
        }

        var candidates = new List<CandidateModel>();
        var missing = new List<string>();
        foreach (var pair in requestMap.OrderBy(static x => x.Key, StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested();

            IAssemblySymbol? assembly = null;
            foreach (var reference in compilation.References)
            {
                if ((compilation.GetAssemblyOrModuleSymbol(reference) is IAssemblySymbol symbol) &&
                    String.Equals(symbol.Name, pair.Key, StringComparison.Ordinal))
                {
                    assembly = symbol;
                    break;
                }
            }

            if (assembly is null)
            {
                missing.Add(pair.Key);
                continue;
            }

            CollectNamespaceCandidates(assembly.GlobalNamespace, pair.Key, pair.Value, compilation, candidates);
        }

        candidates.Sort(static (x, y) => String.CompareOrdinal(x.Factory.ImplementationType, y.Factory.ImplementationType));
        missing.Sort(StringComparer.Ordinal);
        return new ExternalScanResult(new EquatableArray<CandidateModel>(candidates), new EquatableArray<string>(missing));
    }

    // TODO
    private static void CollectNamespaceCandidates(INamespaceSymbol ns, string assemblyName, List<(Regex Regex, string? Namespace, bool WithInterfaces)> filters, Compilation compilation, List<CandidateModel> candidates)
    {
        foreach (var member in ns.GetMembers())
        {
            if (member is INamespaceSymbol nested)
            {
                CollectNamespaceCandidates(nested, assemblyName, filters, compilation, candidates);
            }
            else if (member is INamedTypeSymbol type)
            {
                CollectTypeCandidates(type, assemblyName, filters, compilation, candidates);
            }
        }
    }

    // TODO
    private static void CollectTypeCandidates(INamedTypeSymbol type, string assemblyName, List<(Regex Regex, string? Namespace, bool WithInterfaces)> filters, Compilation compilation, List<CandidateModel> candidates)
    {
        // 入れ子型も対象 (ローカル候補の構文述語と揃える) / nested types included, matching the local candidate predicate
        foreach (var nested in type.GetTypeMembers())
        {
            CollectTypeCandidates(nested, assemblyName, filters, compilation, candidates);
        }

        if ((type.TypeKind != TypeKind.Class) || type.IsAbstract || type.IsStatic || (type.TypeParameters.Length > 0))
        {
            return;
        }

        var namespaceName = type.ContainingNamespace.IsGlobalNamespace ? string.Empty : ToSignature(type.ContainingNamespace);
        var matchedFilter = false;
        foreach (var (regex, filterNamespace, _) in filters)
        {
            if (!regex.IsMatch(type.Name))
            {
                continue;
            }

            if ((filterNamespace is not null) &&
                (namespaceName != filterNamespace) &&
                !namespaceName.StartsWith(filterNamespace + ".", StringComparison.Ordinal))
            {
                continue;
            }

            matchedFilter = true;
            break;
        }

        if (!matchedFilter || !IsReferable(type, compilation) || IsObsoleteErrorClass(type))
        {
            return;
        }

        candidates.Add(new CandidateModel(
            namespaceName,
            type.Name,
            CreateFactoryModel(type, compilation),
            assemblyName,
            filters.Exists(static x => x.WithInterfaces) ? CollectInterfaces(type, compilation, isReferenced: true, out _) : [],
            null,
            true,
            string.Empty,
            0));
    }

    // 参照アセンブリの ComponentModule マーカーから生成モジュール型を収集する (AddGeneratedComponents の集約対象)。
    // アセンブリ属性の走査のみで参照内の型列挙は行わないため、増分ビルドへの影響は参照 1 件あたり属性リスト 1 回分。
    // SDK プロジェクトの参照は推移的に compilation へ渡るため、間接参照のモジュールもフラットに列挙される
    // Collects generated module types from the ComponentModule markers of referenced assemblies (aggregation targets
    // for AddGeneratedComponents). Only assembly attributes are inspected, never the types inside the references, so the
    // incremental cost is one attribute list per reference. SDK projects flow references transitively into the
    // compilation, so indirectly referenced modules are enumerated flat as well.
    // TODO
    private static EquatableArray<string> CollectReferencedModules(Compilation compilation, CancellationToken token)
    {
        var modules = new List<string>();
        foreach (var reference in compilation.References)
        {
            token.ThrowIfCancellationRequested();

            if (compilation.GetAssemblyOrModuleSymbol(reference) is not IAssemblySymbol assembly)
            {
                continue;
            }

            // 自アセンブリと同名の参照は集約しない (自己参照 = 二重登録の防止)
            // References with the same name as the current assembly are never aggregated (guards self references and duplicate registration).
            if (String.Equals(assembly.Name, compilation.AssemblyName, StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var attribute in assembly.GetAttributes())
            {
                if ((attribute.AttributeClass?.ToDisplayString() == "BunnyTail.DependencyInjection.ComponentModuleAttribute") &&
                    (attribute.ConstructorArguments.Length == 1) &&
                    (attribute.ConstructorArguments[0].Value is INamedTypeSymbol moduleType))
                {
                    modules.Add(moduleType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
                }
            }
        }

        modules.Sort(StringComparer.Ordinal);
        return new(modules);
    }

    private static CSharpCompilation CreateReferenceCompilation(ImmutableArray<MetadataReference> references, CompilationKeyModel key) =>
        CSharpCompilation.Create(key.AssemblyName, references: references, options: key.Options as CSharpCompilationOptions);

    // TODO
    private static void EmitGeneratedComponents(SourceProductionContext context, string assemblyName, ComponentModel[] components, List<FactoryModel> unkeyedFactories, List<FactoryModel> keyedFactories, List<(string ElementServiceType, string ElementServiceTypeName, List<FactoryModel> Elements)> enumerableModels, InlineTargetMap inlineMap, EquatableArray<string> referencedModules, List<(string ImplementationType, string PostConstruct)> generatedInitializers, List<ReflectedMemberModel>? reflectedMembers, ScopedSourceMap scopedSources)
    {
        using var builder = new SourceBuilder();
        builder.AutoGenerated();
        builder.EnableNullable();
        builder.Disable(FactoryWarnings);
        builder.NewLine();

        // 属性コンポーネントを持つアセンブリはモジュールマーカーを埋め込み、参照側の集約対象になる
        // Assemblies with attribute components embed the module marker and become aggregation targets for referencing projects.
        if (components.Length > 0)
        {
            builder.AppendLine("[assembly: global::BunnyTail.DependencyInjection.ComponentModule(typeof(global::" + CSharpIdentifier.EscapeQualifiedName(assemblyName) + ".GeneratedComponents))]");
            builder.NewLine();
        }

        builder.Namespace(assemblyName);
        builder.NewLine();

        builder.Using("System.Runtime.CompilerServices");
        builder.NewLine();

        builder.AppendLine("public static class GeneratedComponents");
        builder.BeginScope();

        if (reflectedMembers is not null)
        {
            foreach (var member in reflectedMembers)
            {
                builder.Indent().Append("[global::System.Diagnostics.CodeAnalysis.DynamicDependency(\"").Append(member.Signature).Append("\", \"").Append(member.TypeName).Append("\", \"").Append(member.AssemblyName).Append("\")]").NewLine();
            }
        }

        builder.AppendLine("[ModuleInitializer]");
        builder.AppendLine("internal static void InitializeGeneratedFactories()");
        builder.BeginScope();

        var first = true;
        foreach (var factory in unkeyedFactories)
        {
            if (!first)
            {
                builder.NewLine();
            }

            first = false;
            EmitFactoryRegistration(builder, factory, keyed: false, inlineMap);
        }

        foreach (var factory in keyedFactories)
        {
            if (!first)
            {
                builder.NewLine();
            }

            first = false;
            EmitFactoryRegistration(builder, factory, keyed: true, inlineMap);
        }

        foreach (var (elementServiceType, elementServiceTypeName, elements) in enumerableModels)
        {
            if (!first)
            {
                builder.NewLine();
            }

            first = false;
            EmitEnumerableRegistration(builder, elementServiceType, elementServiceTypeName, elements, inlineMap);
        }

        // [GenerateComponentFactory(PostConstruct = ...)] の初期化メソッド登録 (実行時経路との一致のため)
        // Initializer registrations of [GenerateComponentFactory(PostConstruct = ...)], keeping the runtime path consistent.
        foreach (var (implementationType, postConstruct) in generatedInitializers)
        {
            builder.NewLine();
            builder.Indent().Append("global::BunnyTail.DependencyInjection.Internal.GeneratedFactoryRegistry.RegisterInitializer(typeof(")
                .Append(implementationType)
                .Append("), \"")
                .Append(postConstruct)
                .Append("\");").NewLine();
        }

        builder.EndScope();

        // モジュール 1 個分の登録単位。集約側 (自アセンブリまたは参照元) から呼ばれる連携点で、利用者が呼ぶものではない。
        // 拡張メソッドにしないのは IServiceCollection の補完に出さないため。マーカーが指す型の契約名でもある
        // The registration unit of one module. It is the integration point invoked by the aggregator (this assembly or a
        // referencing one), not something users call. It is deliberately not an extension method so it stays out of
        // IServiceCollection completion, and its name is the contract of the type a marker points at.
        if (components.Length > 0)
        {
            builder.NewLine();
            builder.AppendLine("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");
            builder.AppendLine("public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection RegisterComponents(global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)");
            builder.BeginScope();

            foreach (var component in components)
            {
                if (component.Scope is not null)
                {
                    var source = scopedSources.GetSource(component.Scope);
                    EmitScopedRegistrationCall(builder, component.Scope, source, "RegisterComponent", source.Components.Count, "services");
                    source.Components.Add(component);
                }
                else
                {
                    EmitComponentRegistration(builder, component);
                }
            }

            builder.AppendLine("return services;");
            builder.EndScope();
        }

        // 利用者が呼ぶ唯一の登録メソッド。参照モジュールと自アセンブリの属性コンポーネントを 1 呼び出しで登録する。
        // 参照は推移的に見えるためフラットに列挙し、各モジュールは自分の分だけを登録する (連鎖させると二重登録になる)
        // The only registration method users call. It registers the referenced modules plus this assembly's attribute
        // components in one call. References are visible transitively, so the list is flat and each module registers
        // only its own components (chaining would register duplicates).
        if ((components.Length > 0) || (referencedModules.Count > 0))
        {
            builder.NewLine();
            builder.AppendLine("public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddGeneratedComponents(this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)");
            builder.BeginScope();

            foreach (var module in referencedModules)
            {
                builder.Indent().Append(module).Append(".RegisterComponents(services);").NewLine();
            }

            if (components.Length > 0)
            {
                builder.AppendLine("RegisterComponents(services);");
            }

            builder.AppendLine("return services;");
            builder.EndScope();
        }

        builder.EndScope();

        context.AddSource(GeneratedComponentsHintName, builder);
    }

    private static void EmitScopedRegistrationCall(SourceBuilder builder, NameScopeModel scope, ScopedSource source, string method, int index, string services)
    {
        builder.Indent().Append("global::");
        if (scope.Namespace is not null)
        {
            builder.Append(CSharpIdentifier.EscapeQualifiedName(scope.Namespace)).Append('.');
        }

        builder.Append(source.ClassName).Append('.').Append(method).Append(index).Append('(').Append(services).Append(");").NewLine();
    }

    // 依存解決は ServiceProviderScope への直接呼び出し (sealed) で出力する。
    // MEDI 拡張メソッド経由 (ISupportRequiredService 型テスト + 二重ディスパッチ) より約 0.8ns/件 短い
    // Dependency resolutions are emitted as direct calls on the sealed ServiceProviderScope,
    // about 0.8 ns per dependency shorter than the MEDI extension methods (type test + double dispatch).
    // TODO
    private static void EmitDependencyResolution(SourceBuilder builder, string serviceType, string typeName, int kind, string? keyLiteral, bool isValueType, Dictionary<string, (int Slot, bool Accessor)>? dependencyIndex)
    {
        switch (kind)
        {
            case DependencyKinds.ServiceKey:
                builder.Append('(').Append(typeName).Append(")key!");
                break;
            case DependencyKinds.KeyedExplicit:
                builder.Append("scope.ResolveKeyedService<").Append(typeName).Append(">(").Append(keyLiteral!).Append(')');
                break;
            case DependencyKinds.KeyedInherit:
                builder.Append("scope.ResolveKeyedService<").Append(typeName).Append(">(key)");
                break;
            default:
                if ((dependencyIndex is not null) && dependencyIndex.TryGetValue(serviceType, out var dependencySlot))
                {
                    var slotLiteral = dependencySlot.Slot.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    if (dependencySlot.Accessor)
                    {
                        // アクセサスロット: 実現済み accessor の直接呼び出し (scoped / 不適格 transient など)。
                        // テーブル probe と GetRequiredService ラッパを飛ばす
                        // Accessor slot: direct call on the realized accessor (scoped, non-inlinable transients, ...),
                        // skipping the table probe and the GetRequiredService wrapper.
                        if (isValueType)
                        {
                            builder.Append("global::System.Runtime.CompilerServices.Unsafe.As<global::BunnyTail.DependencyInjection.Internal.DependencyAccessor>(dependencies[").Append(slotLiteral).Append("])!.Unbox<").Append(typeName).Append(">(scope)");
                        }
                        else
                        {
                            builder.Append("global::System.Runtime.CompilerServices.Unsafe.As<global::BunnyTail.DependencyInjection.Internal.DependencyAccessor>(dependencies[").Append(slotLiteral).Append("])!.GetValue<").Append(typeName).Append(">(scope)");
                        }
                    }
                    else if (isValueType)
                    {
                        // インスタンススロット: 解決済み 依存スロットの読み出しのみ。前提検証済みのため参照型は Unsafe.As
                        // Instance slot: just a resolved dependency slot read. Assumptions are validated, so reference types use Unsafe.As.
                        builder.Append('(').Append(typeName).Append(")dependencies[").Append(slotLiteral).Append("]!");
                    }
                    else
                    {
                        builder.Append("global::System.Runtime.CompilerServices.Unsafe.As<").Append(typeName).Append(">(dependencies[").Append(slotLiteral).Append("])!");
                    }
                }
                else
                {
                    builder.Append("scope.ResolveService<").Append(typeName).Append(">()");
                }

                break;
        }
    }

    // 出力される式の中に scope を使う解決が 1 つでもあるか (scope ローカルの要否)。
    // インスタンススロットだけが scope 不要で、アクセサスロットは GetValue(scope) を呼ぶ
    // Whether the emitted body contains any resolution that uses the scope (decides if the scope local is needed).
    // Only instance slots avoid the scope; accessor slots call GetValue(scope).
    // TODO
    private static bool NeedsScope(int kind, string typeName, InlineNode? node, Dictionary<string, (int Slot, bool Accessor)>? dependencyIndex)
    {
        if (node is null)
        {
            if (kind == DependencyKinds.ServiceKey)
            {
                return false;
            }

            if (kind != DependencyKinds.Service)
            {
                return true;
            }

            if ((dependencyIndex is null) || !dependencyIndex.TryGetValue(typeName, out var dependencySlot))
            {
                return true;
            }

            return dependencySlot.Accessor;
        }

        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var i = 0; i < node.Factory.Parameters.Count; i++)
        {
            if (NeedsScope(node.Factory.Parameters[i].Kind, node.Factory.Parameters[i].ServiceType, node.Parameters[i], dependencyIndex))
            {
                return true;
            }
        }

        return false;
    }

    // 出力される式に現れる非インライン依存へ 依存スロットを割り当てる (ネストしたインライン展開の内側も含む)。
    // 一意な direct Singleton はインスタンススロット、それ以外の Service 依存はアクセサスロット
    // (解決可能なことだけを前提とするため、実装型の仮定は持たない)
    // Assigns dependency slots to the non-inlined dependencies appearing in the emitted body, including inside nested
    // inline expansions. Unambiguous direct singletons become instance slots; every other service dependency becomes
    // an accessor slot (which only assumes resolvability, so it carries no implementation assumption).
    // TODO
    private static void CollectDependencySlots(int kind, string typeName, string? typeOfExpression, InlineNode? node, InlineTargetMap map, Dictionary<string, (int Slot, bool Accessor)> dependencyIndex, List<(string Service, string? TypeOfExpression, string? Implementation)> dependencyList)
    {
        if (node is null)
        {
            if ((kind == DependencyKinds.Service) && !dependencyIndex.ContainsKey(typeName))
            {
                var implementation = map.GetSingletonTarget(typeName);
                dependencyIndex[typeName] = (dependencyIndex.Count, implementation is null);
                dependencyList.Add((typeName, typeOfExpression, implementation));
            }

            return;
        }

        for (var i = 0; i < node.Factory.Parameters.Count; i++)
        {
            CollectDependencySlots(node.Factory.Parameters[i].Kind, node.Factory.Parameters[i].ServiceType, node.Factory.Parameters[i].TypeOfExpression, node.Parameters[i], map, dependencyIndex, dependencyList);
        }
    }

    // TODO
    private static void EmitFactoryRegistration(SourceBuilder builder, FactoryModel factory, bool keyed, InlineTargetMap inlineMap)
    {
        // インライン展開の決定。前提 (InlinedDependency) として登録するのはトップレベルの展開のみ。
        // ネストした展開は、展開先コンポーネント自身の登録エントリが採用時に同じ前提を検証するため、
        // 直接依存の検証で推移的に全体が保証される
        // Decide inline expansion. Only top-level expansions are registered as assumptions (InlinedDependency).
        // Nested expansions are validated by the inlined component's own registry entry on adoption, so validating
        // direct dependencies transitively guarantees the whole graph.
        var stack = new List<string> { factory.ImplementationType };
        var parameterNodes = new InlineNode?[factory.Parameters.Count];
        for (var i = 0; i < factory.Parameters.Count; i++)
        {
            if (factory.Parameters[i].Kind == DependencyKinds.Service)
            {
                parameterNodes[i] = TryCreateInlineNode(factory.Parameters[i].ServiceType, inlineMap, stack);
            }
        }

        var propertyNodes = new InlineNode?[factory.InjectProperties.Count];
        for (var i = 0; i < factory.InjectProperties.Count; i++)
        {
            if (factory.InjectProperties[i].Kind == DependencyKinds.Service)
            {
                propertyNodes[i] = TryCreateInlineNode(factory.InjectProperties[i].ServiceType, inlineMap, stack);
            }
        }

        var assumptions = new List<InlineNode>();
        var assumed = new HashSet<string>(StringComparer.Ordinal);
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var node in parameterNodes.Concat(propertyNodes))
        {
            if ((node is not null) && assumed.Add(node.ServiceType))
            {
                assumptions.Add(node);
            }
        }

        // 依存スロット割り当て (unkeyed / keyed 共通。keyed 種別の依存はスロット対象外のまま key / scope 経由)
        // Dependency slot assignment (shared by unkeyed and keyed factories; keyed-kind dependencies stay on the key / scope path).
        var dependencyIndex = new Dictionary<string, (int Slot, bool Accessor)>(StringComparer.Ordinal);
        var dependencyList = new List<(string Service, string? TypeOfExpression, string? Implementation)>();
        for (var i = 0; i < factory.Parameters.Count; i++)
        {
            CollectDependencySlots(factory.Parameters[i].Kind, factory.Parameters[i].ServiceType, factory.Parameters[i].TypeOfExpression, parameterNodes[i], inlineMap, dependencyIndex, dependencyList);
        }

        for (var i = 0; i < factory.InjectProperties.Count; i++)
        {
            CollectDependencySlots(factory.InjectProperties[i].Kind, factory.InjectProperties[i].ServiceType, factory.InjectProperties[i].TypeOfExpression, propertyNodes[i], inlineMap, dependencyIndex, dependencyList);
        }

        var emitDependencyIndex = dependencyList.Count > 0 ? dependencyIndex : null;

        builder.AppendLine(keyed
            ? "global::BunnyTail.DependencyInjection.Internal.GeneratedFactoryRegistry.RegisterKeyed("
            : "global::BunnyTail.DependencyInjection.Internal.GeneratedFactoryRegistry.Register(");
        builder.IndentLevel++;
        builder.Indent().Append("typeof(").Append(factory.ImplementationType).Append("),").NewLine();

        if (factory.Parameters.Count == 0)
        {
            builder.AppendLine("global::System.Type.EmptyTypes,");
        }
        else
        {
            builder.Indent().Append('[');
            for (var i = 0; i < factory.Parameters.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(", ");
                }

                EmitTypeOf(builder, factory.Parameters[i].ServiceType, factory.Parameters[i].TypeOfExpression);
            }

            builder.Append("],").NewLine();
        }

        if ((assumptions.Count > 0) || (dependencyList.Count > 0))
        {
            builder.Indent().Append('[');
            for (var i = 0; i < assumptions.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(", ");
                }

                builder.Append("new global::BunnyTail.DependencyInjection.Internal.InlinedDependency(typeof(").Append(assumptions[i].ServiceType).Append("), typeof(").Append(assumptions[i].Factory.ImplementationType).Append("))");
            }

            builder.Append("],").NewLine();
        }

        if (dependencyList.Count > 0)
        {
            builder.Indent().Append('[');
            for (var i = 0; i < dependencyList.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(", ");
                }

                var (service, typeOfExpression, implementation) = dependencyList[i];
                builder.Append("new global::BunnyTail.DependencyInjection.Internal.DependencyPlan(");
                EmitTypeOf(builder, service, typeOfExpression);
                if (implementation is not null)
                {
                    builder.Append(", typeof(").Append(implementation).Append(')');
                }

                builder.Append(')');
            }

            builder.Append("],").NewLine();
        }

        var lambdaHeader = keyed
            ? (dependencyList.Count > 0 ? "static (provider, key, dependencies) => " : "static (provider, key) => ")
            : (dependencyList.Count > 0 ? "static (provider, dependencies) => " : "static provider => ");

        if ((factory.Parameters.Count == 0) && (factory.InjectProperties.Count == 0) && !factory.HasInitializer)
        {
            builder.Indent().Append(lambdaHeader).Append("new ").Append(factory.ImplementationTypeName).Append("());").NewLine();
        }
        else
        {
            var needsScope = false;
            for (var i = 0; i < factory.Parameters.Count; i++)
            {
                needsScope = needsScope || NeedsScope(factory.Parameters[i].Kind, factory.Parameters[i].ServiceType, parameterNodes[i], emitDependencyIndex);
            }

            for (var i = 0; i < factory.InjectProperties.Count; i++)
            {
                needsScope = needsScope || NeedsScope(factory.InjectProperties[i].Kind, factory.InjectProperties[i].ServiceType, propertyNodes[i], emitDependencyIndex);
            }

            builder.Indent().Append(lambdaHeader.TrimEnd()).NewLine();
            builder.BeginScope();

            if (needsScope)
            {
                builder.AppendLine("var scope = (global::BunnyTail.DependencyInjection.ServiceProviderScope)provider;");
            }

            var terminator = factory.InjectProperties.Count > 0 ? string.Empty : ";";
            if (factory.Parameters.Count == 0)
            {
                builder.Indent().Append("var instance = new ").Append(factory.ImplementationTypeName).Append("()").Append(terminator).NewLine();
            }
            else
            {
                builder.Indent().Append("var instance = new ").Append(factory.ImplementationTypeName).Append('(').NewLine();
                builder.IndentLevel++;
                for (var i = 0; i < factory.Parameters.Count; i++)
                {
                    var parameter = factory.Parameters[i];
                    builder.Indent();
                    EmitArgument(builder, parameterNodes[i], parameter.ServiceType, parameter.ServiceTypeName, parameter.Kind, parameter.KeyLiteral, parameter.IsValueType, factory.Scope is not null, emitDependencyIndex);
                    builder.Append(i < factory.Parameters.Count - 1 ? "," : ")" + terminator).NewLine();
                }

                builder.IndentLevel--;
            }

            if (factory.InjectProperties.Count > 0)
            {
                builder.BeginScope();
                for (var i = 0; i < factory.InjectProperties.Count; i++)
                {
                    var property = factory.InjectProperties[i];
                    builder.Indent().Append(CSharpIdentifier.Escape(property.Name)).Append(" = ");
                    EmitArgument(builder, propertyNodes[i], property.ServiceType, property.ServiceTypeName, property.Kind, property.KeyLiteral, property.IsValueType, factory.Scope is not null, emitDependencyIndex);
                    builder.Append(',').NewLine();
                }

                builder.EndScope(semicolon: true);
            }

            // 初期化コールバック (プロパティ注入の後。PostConstruct 指定が IInitializable より優先)
            // Initialization callback (after property injection; PostConstruct takes precedence over IInitializable).
            if (factory.PostConstruct is not null)
            {
                if (!factory.InvalidPostConstruct)
                {
                    builder.Indent().Append("instance.").Append(CSharpIdentifier.Escape(factory.PostConstruct)).Append("();").NewLine();
                }
            }
            else if (factory.InitializableInterface)
            {
                builder.AppendLine("((global::BunnyTail.DependencyInjection.IInitializable)instance).Initialize();");
            }

            builder.AppendLine("return instance;");

            // lambda ブロックを閉じる (BeginScope の +1 を戻して "});" を出力)
            // Closes the lambda block (undo BeginScope's +1 and emit "});").
            builder.IndentLevel--;
            builder.Indent().Append("});").NewLine();
        }

        builder.IndentLevel--;
    }

    private static void EmitTypeOf(SourceBuilder builder, string type, string? typeOfExpression)
    {
        if (typeOfExpression is null)
        {
            builder.Append("typeof(").Append(type).Append(')');
        }
        else
        {
            builder.Append(typeOfExpression);
        }
    }

    // 生成 enumerable ファクトリ: 全要素 transient の実体化を配列リテラルへ畳む
    // Generated enumerable factory folding the all-transient materialization into an array literal.
    // TODO
    private static void EmitEnumerableRegistration(SourceBuilder builder, string elementServiceType, string elementServiceTypeName, List<FactoryModel> elements, InlineTargetMap inlineMap)
    {
        var stack = new List<string>();
        var nodes = new InlineNode?[elements.Count];
        var needsScope = false;
        for (var i = 0; i < elements.Count; i++)
        {
            var element = elements[i];
            var children = new InlineNode?[element.Parameters.Count];
            for (var j = 0; j < element.Parameters.Count; j++)
            {
                if (element.Parameters[j].Kind == DependencyKinds.Service)
                {
                    children[j] = TryCreateInlineNode(element.Parameters[j].ServiceType, inlineMap, stack);
                }

                needsScope = needsScope || NeedsScope(element.Parameters[j].Kind, element.Parameters[j].ServiceType, children[j], null);
            }

            nodes[i] = new InlineNode(element.ImplementationType, element, children);
        }

        builder.AppendLine("global::BunnyTail.DependencyInjection.Internal.GeneratedFactoryRegistry.RegisterEnumerable(");
        builder.IndentLevel++;
        builder.Indent().Append("typeof(").Append(elementServiceType).Append("),").NewLine();

        builder.Indent().Append('[');
        for (var i = 0; i < elements.Count; i++)
        {
            if (i > 0)
            {
                builder.Append(", ");
            }

            builder.Append("typeof(").Append(elements[i].ImplementationType).Append(')');
        }

        builder.Append("],").NewLine();

        builder.AppendLine("static provider =>");
        builder.BeginScope();
        if (needsScope)
        {
            builder.AppendLine("var scope = (global::BunnyTail.DependencyInjection.ServiceProviderScope)provider;");
        }

        builder.Indent().Append("return new ").Append(elementServiceTypeName).Append("[]").NewLine();
        builder.AppendLine("{");
        builder.IndentLevel++;
        for (var i = 0; i < elements.Count; i++)
        {
            builder.Indent();
            EmitInlineNew(builder, nodes[i]!, null);
            builder.Append(',').NewLine();
        }

        builder.IndentLevel--;
        builder.AppendLine("};");

        builder.IndentLevel--;
        builder.Indent().Append("});").NewLine();
        builder.IndentLevel--;
    }

    // インライン展開ノードがあればリテラル new を、なければ従来の解決式を出力する
    // Emits a literal new when an inline node exists, otherwise the ordinary resolution expression.
    // TODO
    private static void EmitArgument(SourceBuilder builder, InlineNode? node, string serviceType, string typeName, int kind, string? keyLiteral, bool isValueType, bool isScoped, Dictionary<string, (int Slot, bool Accessor)>? dependencyIndex)
    {
        if (node is null)
        {
            EmitDependencyResolution(builder, serviceType, typeName, kind, keyLiteral, isValueType, dependencyIndex);
        }
        else if (isScoped)
        {
            builder.Append("global::System.Runtime.CompilerServices.Unsafe.As<").Append(typeName).Append(">(");
            EmitInlineNew(builder, node, dependencyIndex);
            builder.Append(')');
        }
        else
        {
            EmitInlineNew(builder, node, dependencyIndex);
        }
    }

    // transient 依存のリテラル new 展開。同一依存も使用箇所ごとに new を出力する
    // (MEDI 互換: transient は都度新規生成。インスタンスを共有してはならない)
    // Literal new expansion of transient dependencies. The same dependency gets a fresh new at every use site
    // (MEDI compatible: transients are created per use and must never be shared).
    // TODO
    private static void EmitInlineNew(SourceBuilder builder, InlineNode node, Dictionary<string, (int Slot, bool Accessor)>? dependencyIndex)
    {
        builder.Append("new ").Append(node.Factory.ImplementationTypeName).Append('(');
        for (var i = 0; i < node.Factory.Parameters.Count; i++)
        {
            if (i > 0)
            {
                builder.Append(", ");
            }

            var parameter = node.Factory.Parameters[i];
            EmitArgument(builder, node.Parameters[i], parameter.ServiceType, parameter.ServiceTypeName, parameter.Kind, parameter.KeyLiteral, parameter.IsValueType, isScoped: false, dependencyIndex);
        }

        builder.Append(')');
    }

    // TODO
    private static void EmitComponentRegistration(SourceBuilder builder, ComponentModel component)
    {
        var implementationType = component.Factory.ImplementationTypeName;

        // Tracking is declared only on the Transient attribute. It routes the registration through the tracking aware overloads.
        var tracking = component.Tracking is not null ? "global::BunnyTail.DependencyInjection.DisposableTracking." + component.Tracking : null;
        var extensions = tracking is not null ? TrackingServiceCollectionExtensionsReference : ServiceCollectionExtensionsReference;

        var keyLiteral = component.KeyLiteral;
        if (component.IsKeyExpression)
        {
            builder.BeginScope();
            builder.Indent().Append("var serviceKey = ").Append(component.KeyLiteral!).Append(';').NewLine();
            keyLiteral = "serviceKey";
        }

        builder.Indent().Append(extensions).Append(keyLiteral is not null ? ".AddKeyed" : ".Add").Append(component.Lifetime).Append('<');
        if (component.AsTypeName is not null)
        {
            builder.Append(component.AsTypeName).Append(", ");
        }

        builder.Append(implementationType).Append(">(services");
        if (keyLiteral is not null)
        {
            builder.Append(", ").Append(keyLiteral);
        }

        if (tracking is not null)
        {
            builder.Append(", ").Append(tracking);
        }

        builder.Append(");").NewLine();
        foreach (var interfaceType in component.Interfaces)
        {
            EmitForwardingRegistration(builder, "services", component.Lifetime, interfaceType, implementationType, keyLiteral);
        }

        if (component.IsKeyExpression)
        {
            builder.EndScope();
        }
    }

    private static void EmitForwardingRegistration(SourceBuilder builder, string services, string lifetime, TypeNameModel interfaceType, string implementationType, string? keyLiteral)
    {
        if (interfaceType.IsUncertain)
        {
            builder.Indent().Append("if (typeof(").Append(interfaceType.Name).Append(").IsInterface)").NewLine();
            builder.BeginScope();
        }

        builder.Indent().Append(services).Append(".Add(new ").Append(ForwardingServiceDescriptorReference).Append("(typeof(").Append(interfaceType.Name).Append("), ");
        if (keyLiteral is not null)
        {
            builder.Append(keyLiteral).Append(", static (provider, key) => ").Append(ServiceResolverReference).Append(".Resolve(provider, typeof(").Append(implementationType).Append("), key), ");
        }
        else
        {
            builder.Append("static provider => ").Append(ServiceResolverReference).Append(".Resolve(provider, typeof(").Append(implementationType).Append(")), ");
        }

        builder.Append(ServiceLifetimeReference).Append('.').Append(lifetime).Append(", typeof(").Append(implementationType).Append(")));").NewLine();

        if (interfaceType.IsUncertain)
        {
            builder.EndScope();
        }
    }

    // TODO
    private static void EmitConventionClass(
        SourceProductionContext context,
        string? classNamespace,
        string className,
        string hintName,
        List<ConventionMethodModel> methods,
        ScopedSourceMap scopedSources)
    {
        using var builder = new SourceBuilder();
        builder.AutoGenerated();
        builder.EnableNullable();
        builder.Disable("CS0612, CS0618");
        builder.NewLine();

        if (classNamespace is not null)
        {
            builder.Namespace(classNamespace);
            builder.NewLine();
        }

        builder.Indent().Append("partial class ").Append(CSharpIdentifier.EscapeTypeName(className)).NewLine();
        builder.BeginScope();

        var first = true;
        foreach (var method in methods)
        {
            if (!first)
            {
                builder.NewLine();
            }

            first = false;
            EmitConventionMethod(builder, method, scopedSources);
        }

        builder.EndScope();

        context.AddSource(hintName, builder);
    }

    private static string MakeConventionHintName(string? classNamespace, string className)
    {
        var hintName = HintNameBuilder.Build(classNamespace, className);
        return String.Equals(hintName, GeneratedComponentsHintName, StringComparison.OrdinalIgnoreCase)
            ? HintNameBuilder.Build(classNamespace, className, "Registration")
            : hintName;
    }

    // TODO
    private static void EmitConventionMethod(SourceBuilder builder, ConventionMethodModel method, ScopedSourceMap scopedSources)
    {
        var services = method.ParameterName;
        builder.Indent().Append(method.Signature).NewLine();
        builder.BeginScope();

        foreach (var registration in method.Registrations)
        {
            if (registration.Scope is not null)
            {
                var source = scopedSources.GetSource(registration.Scope);
                EmitScopedRegistrationCall(builder, registration.Scope, source, "RegisterConvention", source.Registrations.Count, services);
                source.Registrations.Add(registration);
            }
            else
            {
                EmitConventionRegistration(builder, services, registration);
            }
        }

        builder.Indent().Append("return ").Append(services).Append(';').NewLine();
        builder.EndScope();
    }

    private static void EmitConventionRegistration(SourceBuilder builder, string services, ConventionRegistrationModel registration)
    {
        var implementationType = registration.Factory.ImplementationTypeName;

        // 属性登録と同一規則: 既定は実装のみ / As はサービス型を置換 / WithInterfaces は実装 + 委譲
        // Same rules as the lifetime attributes: implementation only by default, As replaces the service type,
        // WithInterfaces adds a delegate registration per directly declared interface.
        if (registration.ServiceType is not null)
        {
            builder.Indent().Append(ServiceCollectionExtensionsReference).Append(".Add").Append(registration.Lifetime).Append('<');
            if (registration.AsTypeName is not null)
            {
                builder.Append(registration.AsTypeName).Append(", ");
            }

            builder.Append(implementationType).Append(">(").Append(services).Append(");").NewLine();
        }

        foreach (var interfaceType in registration.Interfaces)
        {
            EmitForwardingRegistration(builder, services, registration.Lifetime, interfaceType, implementationType, null);
        }
    }

    private static void EmitScopedSource(SourceProductionContext context, NameScopeModel scope, ScopedSource source, InlineTargetMap inlineMap)
    {
        using var builder = new SourceBuilder();
        builder.AutoGenerated();
        builder.EnableNullable();
        builder.Disable(FactoryWarnings);
        builder.NewLine();

        builder.Usings(scope.Usings, isInNamespace: false);
        if (scope.Namespace is not null)
        {
            builder.Namespace(scope.Namespace);
            builder.NewLine();
        }

        builder.Usings(scope.Usings, isInNamespace: true);

        builder.Indent().Append("internal static class ").Append(source.ClassName).NewLine();
        builder.BeginScope();

        var first = true;
        if (source.Factories.Count > 0)
        {
            first = false;
            builder.AppendLine("[global::System.Runtime.CompilerServices.ModuleInitializer]");
            builder.AppendLine("internal static void InitializeGeneratedFactories()");
            builder.BeginScope();
            foreach (var (factory, keyed) in source.Factories)
            {
                EmitFactoryRegistration(builder, factory, keyed, inlineMap);
            }

            builder.EndScope();
        }

        for (var i = 0; i < source.Components.Count; i++)
        {
            if (!first)
            {
                builder.NewLine();
            }

            first = false;
            BeginScopedRegistration(builder, "RegisterComponent", i);
            EmitComponentRegistration(builder, source.Components[i]);
            builder.EndScope();
        }

        for (var i = 0; i < source.Registrations.Count; i++)
        {
            if (!first)
            {
                builder.NewLine();
            }

            first = false;
            BeginScopedRegistration(builder, "RegisterConvention", i);
            EmitConventionRegistration(builder, "services", source.Registrations[i]);
            builder.EndScope();
        }

        builder.EndScope();

        context.AddSource(source.HintName, builder);
    }

    private static void BeginScopedRegistration(SourceBuilder builder, string method, int index)
    {
        builder.Indent().Append("internal static void ").Append(method).Append(index).Append("(global::").Append(ServiceCollectionName).Append(" services)").NewLine();
        builder.BeginScope();
    }
}
