// Copyright (c) All contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace MessagePack.Analyzers.CodeFixes;

/// <summary>
/// Changes <c>[ReservedKey(n)]</c> to <c>[ReservedUnionKey(n)]</c> when the former was applied to the base type of a union by mistake.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(MsgPack020CodeFixProvider)), Shared]
public class MsgPack020CodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create(MsgPack00xMessagePackAnalyzer.IneffectiveReservationId);

    public override FixAllProvider GetFixAllProvider()
    {
        return WellKnownFixAllProviders.BatchFixer;
    }

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        if (await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false) is not SyntaxNode root)
        {
            return;
        }

        foreach (Diagnostic diagnostic in context.Diagnostics)
        {
            // The other diagnostics with this ID have no automatic fix.
            if (diagnostic.Properties.ContainsKey(MsgPack00xMessagePackAnalyzer.ChangeToReservedUnionKeyPropertyName)
                && root.FindNode(diagnostic.Location.SourceSpan).FirstAncestorOrSelf<AttributeSyntax>() is AttributeSyntax attribute)
            {
                context.RegisterCodeFix(
                    CodeAction.Create(
                        "Change to [ReservedUnionKey]",
                        cancellationToken => Task.FromResult(ChangeToReservedUnionKey(context.Document, root, attribute)),
                        nameof(MsgPack020CodeFixProvider)),
                    diagnostic);
            }
        }
    }

    private static Document ChangeToReservedUnionKey(Document document, SyntaxNode root, AttributeSyntax attribute)
    {
        // Keep the qualifier, if there is one.
        SimpleNameSyntax oldName = attribute.Name switch
        {
            QualifiedNameSyntax qualified => qualified.Right,
            AliasQualifiedNameSyntax aliasQualified => aliasQualified.Name,
            _ => (SimpleNameSyntax)attribute.Name,
        };
        string newName = oldName.Identifier.ValueText.EndsWith("Attribute", StringComparison.Ordinal) ? "ReservedUnionKeyAttribute" : "ReservedUnionKey";

        return document.WithSyntaxRoot(root.ReplaceNode(oldName, SyntaxFactory.IdentifierName(newName).WithTriviaFrom(oldName)));
    }
}
