// Copyright (c) All contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using MessagePack.SourceGenerator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

public class ReservationGenerationTests
{
    [Fact]
    public async Task ReservationsDoNotAffectGeneratedCode()
    {
        const string Source =
            """
            using MessagePack;

            [MessagePackObject]
            RESERVE_INT_KEY
            public class IntKeys
            {
                [Key(0)] public int A { get; set; }
                [Key(2)] public E B { get; set; }
            }

            [MessagePackObject(true)]
            RESERVE_STRING_KEY
            public class StringKeys
            {
                public int A { get; set; }
            }

            [Union(0, typeof(IntKeys2))]
            RESERVE_UNION_KEY
            public interface IUnion { }

            [MessagePackObject]
            public class IntKeys2 : IUnion { }

            RESERVE_ENUM_VALUE
            public enum E { A = 0, C = 2 }
            """;

        string withReservations = Source
            .Replace("RESERVE_INT_KEY", "[ReservedKey(1, Reason = \"removed\")]")
            .Replace("RESERVE_STRING_KEY", "[ReservedKey(\"B\")]")
            .Replace("RESERVE_UNION_KEY", "[ReservedUnionKey(1)]")
            .Replace("RESERVE_ENUM_VALUE", "[ReservedEnumValue(1, \"B\")]");
        string withoutReservations = Source
            .Replace("RESERVE_INT_KEY", string.Empty)
            .Replace("RESERVE_STRING_KEY", string.Empty)
            .Replace("RESERVE_UNION_KEY", string.Empty)
            .Replace("RESERVE_ENUM_VALUE", string.Empty);

        (string HintName, string Source)[] expected = await GenerateAsync(withoutReservations);
        Assert.NotEmpty(expected);
        Assert.Equal(expected, await GenerateAsync(withReservations));
    }

    private static async Task<(string HintName, string Source)[]> GenerateAsync(string source)
    {
        CSharpCompilation compilation = CSharpCompilation.Create(
            "Test",
            new[] { CSharpSyntaxTree.ParseText(source) },
            await ReferencesHelper.DefaultTargetFrameworkReferences.ResolveAsync(LanguageNames.CSharp, CancellationToken.None),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Compilation input = ReferencesHelper.AddMessagePackReferences(compilation, ReferencesSet.MessagePack);

        GeneratorDriverRunResult result = CSharpGeneratorDriver.Create(new MessagePackGenerator())
            .RunGeneratorsAndUpdateCompilation(input, out Compilation output, out _)
            .GetRunResult();
        Assert.Empty(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        return result.Results.Single().GeneratedSources.Select(s => (s.HintName, s.SourceText.ToString())).ToArray();
    }
}
