namespace Matchmark.Specs.Tests;

/// <summary>
/// Every small way to break a valid document, for comparing a reader with the specification's schema: each field removed,
/// each value replaced by one of another type, an unknown field added to each object, and each array emptied or given a
/// repeat of its first item. Each mutation is the whole document, labelled by where and how it changed.
/// </summary>
internal static class Mutations
{
    public static IEnumerable<(string Label, AnyJson Document)> Of(AnyJson document) => Of(document, string.Empty);

    private static IEnumerable<(string Label, AnyJson Changed)> Of(AnyJson value, string pointer)
    {
        if (value is AnyJson.Object { Members: var fields })
        {
            foreach (var field in fields)
            {
                yield return ($"{pointer}/{field.Name} removed", new AnyJson.Object([.. fields.Where(f => f != field)]));
            }

            yield return ($"{pointer} with an unknown field", new AnyJson.Object([.. fields, new("invalidField", new AnyJson.Number("1"))]));
        }

        if (value is AnyJson.List { Items: { Count: > 0 } elements })
        {
            yield return ($"{pointer} emptied", new AnyJson.List([]));
            yield return ($"{pointer} with its first item repeated", new AnyJson.List([.. elements, elements[0]]));
        }

        if (pointer.Length > 0)
        {
            yield return value is AnyJson.Text ? ($"{pointer} as Number", new AnyJson.Number("12345")) : ($"{pointer} as String", new AnyJson.Text("a string"));
        }

        // Each change to what's inside, with the rest of this value around it.
        switch (value)
        {
            case AnyJson.Object { Members: var members }:
                for (var i = 0; i < members.Count; i++)
                {
                    foreach (var (label, changed) in Of(members[i].Value, Pointer.Join(pointer, members[i].Name)))
                    {
                        yield return (label, new AnyJson.Object([.. members.Take(i), members[i] with { Value = changed }, .. members.Skip(i + 1)]));
                    }
                }

                break;
            case AnyJson.List { Items: var items }:
                for (var i = 0; i < items.Count; i++)
                {
                    foreach (var (label, changed) in Of(items[i], Pointer.Join(pointer, i)))
                    {
                        yield return (label, new AnyJson.List([.. items.Take(i), changed, .. items.Skip(i + 1)]));
                    }
                }

                break;
        }
    }

    /// <summary>Where a reader and a schema disagree over a document's mutations: each one, labelled with both verdicts.</summary>
    public static List<string> Disagreements(AnyJson document, Func<AnyJson, IReadOnlyList<Problem>> read, Json.Schema.JsonSchema schema)
    {
        var disagreements = new List<string>();
        foreach (var (label, mutated) in Of(document))
        {
            var problems = read(mutated);
            var schemaValid = schema.Allows(mutated);
            if ((problems.Count == 0) != schemaValid)
            {
                disagreements.Add($"{label}: the schema says {(schemaValid ? "valid" : "invalid")}, the reader {(problems.Count == 0 ? "valid" : string.Join("; ", problems))}");
            }
        }

        return disagreements;
    }
}
