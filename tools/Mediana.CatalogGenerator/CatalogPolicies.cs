// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Microsoft.CodeAnalysis;

namespace Mediana.CatalogGenerator
{
    internal class CatalogPolicies
    {
        private static readonly DiagnosticDescriptor Conflict = new("MED001", "Conflicting catalog registrations",
            "Only one provider or exclusion can be specified for '{0}'", "Catalog", DiagnosticSeverity.Error, true);
        private static readonly DiagnosticDescriptor Constructor = new("MED002", "Missing catalog provider",
            "'{0}' cannot be constructed without arguments. Supply a CatalogProvider or exclude it from registration",
            "Catalog", DiagnosticSeverity.Error, true);
        private static readonly DiagnosticDescriptor Invalid = new("MED003", "Invalid catalog provider",
            "Catalog provider '{0}' must be a readable, non-indexed property for a registered implementation or its array",
            "Catalog", DiagnosticSeverity.Error, true);

        private readonly Dictionary<ISymbol, IPropertySymbol?> entries = new(SymbolEqualityComparer.Default);

        internal CatalogPolicies(Compilation compilation, INamedTypeSymbol catalog, IReadOnlySet<ISymbol> contracts,
            SourceProductionContext context)
        {
            INamedTypeSymbol? exclude = compilation.GetTypeByMetadataName("Mediana.CatalogExcludeAttribute`1");
            INamedTypeSymbol? provider = compilation.GetTypeByMetadataName("Mediana.CatalogProviderAttribute");
            foreach (AttributeData attribute in catalog.GetAttributes())
            {
                if (attribute.AttributeClass is INamedTypeSymbol type &&
                    SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, exclude))
                {
                    Register(type.TypeArguments[0], null, attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation());
                }
            }
            foreach (IPropertySymbol property in catalog.GetMembers().OfType<IPropertySymbol>())
            {
                if (provider is null || !property.GetAttributes().Any(item =>
                    SymbolEqualityComparer.Default.Equals(item.AttributeClass, provider)))
                {
                    continue;
                }
                ITypeSymbol implementation = property.Type is IArrayTypeSymbol array ? array.ElementType : property.Type;
                if (property.GetMethod is null || property.IsIndexer ||
                    implementation is not INamedTypeSymbol { TypeKind: TypeKind.Class, IsAbstract: false, DeclaredAccessibility: Accessibility.Public } ||
                    !implementation.AllInterfaces.Any(contracts.Contains) || property.Type is IArrayTypeSymbol { Rank: > 1 })
                {
                    context.ReportDiagnostic(Diagnostic.Create(Invalid, property.Locations.FirstOrDefault(), property.Name));
                    continue;
                }
                Register(implementation, property, property.Locations.FirstOrDefault());
            }

            void Register(ITypeSymbol type, IPropertySymbol? property, Location? location)
            {
                if (!entries.TryAdd(type, property))
                {
                    context.ReportDiagnostic(Diagnostic.Create(Conflict, location, type.ToDisplayString()));
                }
            }
        }

        internal bool TryResolve(INamedTypeSymbol type, SourceProductionContext context, out IPropertySymbol? provider)
        {
            if (entries.TryGetValue(type, out provider))
            {
                return provider is not null;
            }
            if (!type.IsGenericType && CanConstruct(type))
            {
                return true;
            }
            context.ReportDiagnostic(Diagnostic.Create(Constructor, type.Locations.FirstOrDefault(location => location.IsInSource),
                type.ToDisplayString()));
            entries.Add(type, null);
            return false;
        }

        private static bool CanConstruct(INamedTypeSymbol type)
        {
            int optional = 0;
            foreach (IMethodSymbol constructor in type.InstanceConstructors)
            {
                if (constructor.DeclaredAccessibility != Accessibility.Public)
                {
                    continue;
                }
                if (constructor.Parameters.Length == 0)
                {
                    return true;
                }
                if (constructor.Parameters.All(parameter => parameter.IsOptional || parameter.IsParams))
                {
                    optional++;
                }
            }
            return optional == 1;
        }
    }
}
