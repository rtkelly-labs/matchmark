# The `references` trait

One of the [invariants across a collection](../invariants.md); the rules every trait follows are under
[common rules](../invariants.md#common-rules).

**Built.** The Ledger declares a transfer's `from` and `to` (its overlay), and its real server passes the checks;
`TraitTests` shows each `onDelete` in the twin, and the suite catching a twin without the declaration.

```yaml
x-matchmark-references:
  ownerId:
    target: /owners/{ownerId}   # the item path of the collection referred to
    onDelete: restrict          # restrict (default), cascade, clear, or none
    required: true              # a null or absent value is allowed when false
    status: 400                 # optional: the status a reference to nothing answers with
```

Keyed by field. `target` is the item path; the referred resource is the one whose id is the field's value.

**Semantics.** On a write, the referred resource must exist (in the same parent scope for nested collections). When the
referred resource is deleted: `restrict` refuses the delete while anything refers to it; `cascade` deletes what refers to
it; `clear` sets the field to null (the field must be nullable, else `MM027`); `none` leaves dangling references, which
are then allowed.

**Twin.** Checks the target on writes; applies `onDelete` on deletes.

**Suite.** After the first successful create of a referring resource:
- `{op}: references {field} to nothing`: the same create with the field set to an id of its type that a read of the
  target confirms is missing (404), expecting the unknown-target status;
- `{op}: references {field} still referring`, for `restrict` when the target can be deleted: a fresh target and a fresh
  resource referring to it are created, then the target is deleted, which must be refused.

Checked as `ReferenceHolds`: an accepted reference to nothing, or an accepted restricted delete, is a failure. Both need
a target that keeps state, so they run with workflows on. For `cascade` and `clear`, a fresh target and a resource
referring to it are created, the target is deleted, and the referrer read back: `{op}, references {field} cascade` fails
when it's still there, `{op}, references {field} clear` when the field still has a value (**Built**, `TraitTests`).

**Generator.** `{Api}Invariants.References` lists them (`new LedgerReference("Transfer", "from", "/accounts/{accountId}",
"restrict")`), for a foreign key. MM027 reports an unknown field, a target path the spec doesn't have, an unknown
`onDelete`, and `clear` on a field that can't be null. When the project also references EF Core, the `Server` part adds
`modelBuilder.ApplyLedgerReferences<TransferRecord, AccountRecord>("Transfer", "/accounts/{accountId}", map)`: a foreign
key for each of the schema's references to that path, with its `onDelete` (**Built**, `EntityReferenceTests`, on SQLite).
`map` names the entity property for a JSON field (default: the field in Pascal case), as for
[unique keys](unique.md). It needs no navigation: a relationship the entity already has on that property, by a
navigation or configured before the call, is kept and given the `onDelete`. A reference declared `none` gets no foreign
key, which would refuse the dangling references it allows, and a pair the spec doesn't declare throws.
