# The `unique` trait

One of the [invariants across a collection](../invariants.md); the rules every trait follows are under
[common rules](../invariants.md#common-rules).

**Built.** The Pet Store and the Shelter declare their unique names. What it showed on the Pet Store: the twin from the
spec alone, with the declaration, scores 93.2% against the real service (96 of 103 steps), exactly what the hand-written
owned code scored on the spec without it, and the suite catches a twin of the bare spec on all three cases
(`TwinTests`).

```yaml
x-matchmark-unique:
  - fields: [name]          # one key; two or more fields make a compound key
    ignoreCase: false       # compare strings case-insensitively (ordinal, invariant culture)
    scope: collection       # collection (default), or parent for a nested collection
    nulls: distinct         # distinct (default, as SQL unique indexes do), or equal
```

A list, so a schema can have several keys (`[sku]` and `[name, category]`). `scope: parent` and `nulls` are read; the
twin compares within the collection it holds, which for a nested path is one parent's.

**Semantics.** For every two resources in the scope, the values of the key's fields differ. Under `nulls: distinct`, a
resource with any key field null or absent doesn't collide. Under `ignoreCase`, strings are compared after
`ToUpperInvariant`. Writes that can break it: a create (`POST` to the collection), a `PUT` that creates or replaces, a
`PATCH` that changes a key field. Changing a resource to its own current value never collides.

**Twin.** Before storing, finds any other resource in scope with the same key and answers the status above. Replaces
owned code such as the Pet Store's `Taken` behaviour in `TwinTests`.

**Suite.** Generated cases, each expecting the violation status:

| Case | Request |
|:--|:--|
| `{op}: unique {fields} taken` | create with a key another case already created |
| `{op}: unique {fields} taken, other case` | the same, in a different case, when `ignoreCase` |
| `{op}: unique {fields} renamed into` | `PUT` or `PATCH` a second resource to the first's key |

Each runs once per create operation, after its first successful valid case, with a fresh `Idempotency-Key` so a repeat
isn't a replay. A fresh key succeeding is already every valid case. Checked as `UniqueEnforced`: accepted is a failure,
refused with another status than the documented one a warning. The checks need a target that keeps state, so they run
only with workflows on (a stateless fake runs with them off).

**Audit.** Rule `unique-declared`: a create (a `POST` with a 201) that documents 409, whose created schema declares no
`x-matchmark-unique`, gets a note. Not when the create takes an `Idempotency-Key`: its 409 is the draft's "still being
processed" (the Orders sample).

**Fidelity loop.** `FidelityLoop.ProposeUnique(twin, fidelity)`: a mismatch where the twin answered 2xx and the real API
409, on a create whose body repeats a string an earlier create to the same collection sent, is proposed as a `unique`
declaration on that field (ignoring case when only the case differed), for a person to review.

**Generator.** The `Contract` part's `PetStoreInvariants.Unique` lists the keys
(`new PetStoreUniqueKey("Pet", new[] { "name" }, true)`), for a service to apply to its storage (Q46). When the project
also references EF Core, the `Server` part adds `modelBuilder.ApplyPetStoreUnique<PetRecord>("Pet", map)`: a unique
index per key, where `map` names the entity property for a JSON field (default: the field in Pascal case), since the
stored entity and the API model are different types. Ignoring case is the store's (the Pet Store's `NOCASE` column).
The helper is generated into the service, which already references EF Core, so Matchmark.Conformance needn't.
