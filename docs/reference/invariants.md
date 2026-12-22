# Invariants across a collection

Decision Q44 ([decisions](../decisions-second-round.md)). **All seven traits are Built**, end to end: `unique`,
`references`, `derived`, `order`, `limit`, `conserved` and `scoped`. This page specifies a fifth scope of invariant, the rules that hold across every resource in a collection,
and the vocabulary Matchmark reads for it.

## Why

Matchmark reads invariants in four scopes today ([extensions](extensions.md)):

| Scope | Example | Extension |
|:--|:--|:--|
| One payload | a booking ends after it starts | `x-matchmark-rules` (CEL) |
| One request's parameters | a room or a desk, not both | `x-dependencies` (IDL) |
| A request and its response | the created pet has the name sent | `x-matchmark-ensures` (Arazzo criteria) |
| Two readings of one resource | a version only goes up | `x-matchmark-transitions` (CEL) |

None can say *no two pets share a name*. That needs the whole collection, and it is most of what a twin gets wrong:
- the Pet Store twin's only gap was a unique name, written by hand as owned code;
- on the Ledger, a derived balance took held-out fidelity from 61.9% to 85.7%, and what remains looks like transfers
  conserving money and referring to accounts that exist.

**Behaviour as data, built once.** Each trait below is a declaration, read by one implementation in Matchmark, so no
team writes it again for their API. One declaration feeds five consumers:

```mermaid
flowchart LR
    D["x-matchmark-unique<br/>on a schema, or in an overlay"] --> TW["Twin<br/>enforces it"]
    D --> SU["Suite<br/>generates cases, checks the service"]
    D --> AU["Audit<br/>suggests it, checks it's consistent"]
    D --> GE["Generator<br/>metadata for the service's storage"]
    FL["Fidelity loop<br/>mismatches"] -->|proposes| D
```

**Where declarations stop.** If a behaviour is a property of data visible through the API, declare it. If it needs
knowledge the API doesn't expose (pricing, fraud rules, time-driven work, side effects, other APIs' state), write it as
the twin's owned code, or use a [service session](sessions.md#service-sessions). Each trait must earn its place by the
fidelity it adds across the corpus.

## The traits

| Trait | Extension | Says | Twin | Suite |
|:--|:--|:--|:--|:--|
| [unique](traits/unique.md) (**Built**) | `x-matchmark-unique` | no two resources share these values | enforces | duplicates, case variants, renames into a taken value |
| [references](traits/references.md) (**Built**) | `x-matchmark-references` | this value names a resource that exists | enforces, and on delete restricts, cascades or clears | references to nothing; deleting what's referenced |
| [derived](traits/derived.md) (**Built**) | `x-matchmark-derived` | this value is computed from the request or the resource | computes it | checks each response's value |
| [conserved](traits/conserved.md) (**Built**) | `x-matchmark-conserved` | a total over the collection doesn't change | checks only; the change itself is owned code | reads the total before and after |
| [scoped](traits/scoped.md) (**Built**) | `x-matchmark-scoped` | a resource belongs to the principal that created it | filters by token | a second principal can't see or change it |
| [limit](traits/limit.md) (**Built**) | `x-matchmark-limit` | at most n resources per scope | enforces | the n + 1th create |
| [order](traits/order.md) (**Built**) | `x-matchmark-order` | a list is sorted this way | sorts | checks order, across pages too |

Rules that span a collection but fit no trait are not given a general escape hatch yet (a CEL rule over the whole
collection was considered: it can be checked, but neither the twin nor the suite can act on it). Immutable fields need
no trait: `x-matchmark-transitions` already says `self.sku == oldSelf.sku`.

A trait is Built when the twin enforces it with no owned code (`conserved` is only checked: its change is the owned
code's), the suite catches a service that breaks it (an
injected fault, as every check is proven), the audit suggests it, and the fidelity of the corpus samples that need it
doesn't fall. A trait declared wrongly is MM027, and a breaking operation that documents no status is MM028
([diagnostics](diagnostics.md)).

## Common rules

These apply to every trait.

**Placement.** A trait goes on the component schema of the resource (`components.schemas.Pet`), except `order`, which
goes on a list operation. An overlay can add it, so a spec you don't own needn't change:

```yaml
overlay: 1.2.0
info: { title: Pet Store behaviour, version: 1.0.0 }
actions:
  - target: $.components.schemas.Pet
    update:
      x-matchmark-unique:
        - fields: [name]
          ignoreCase: true
```

**The collection.** A schema's collection is the path whose `POST` (or `PUT` to an item path) creates it and whose `GET`
lists it, as the twin infers today: `/pets` and `/pets/{petId}`. A nested path (`/owners/{ownerId}/pets`) is one
collection per parent; `scope: parent` limits a trait to it.

**Fields** are JSON property names as the spec writes them. A nested field is a dotted path (`details.kind`). An unknown
field is diagnostic `MM027`.

**The status a violation answers with** is taken from the operation that breaks the trait, never invented:

| Trait | Statuses tried, in order |
|:--|:--|
| unique, limit | 409, 422, 400 |
| references (an unknown target) | 422, 404, 400 |
| references (deleting what's still referenced, `restrict`) | 409, 422 |
| scoped (another principal's resource) | 404, 403 |

A trait may name its status (`status: 400`), which wins: the Ledger documents 422 for a reused Idempotency-Key, but answers
an unknown account with 400, so its references say so. Otherwise the first status the operation documents is used. When
it documents none of them, the trait still holds in the twin (answered with the first status in the list, as a problem),
and the generator reports the gap (`MM028`), unless the declaration names its status.

**The problem body** follows the documented response's schema; for a validation problem, the error is keyed by the
field: `{"errors": {"name": ["Must be unique: another pet has it."]}}`.

**What the generator does.** The generated server can't enforce a collection rule: it has no storage, and a check before
writing races with another request. Enforcement belongs to the service's storage (a unique index, a foreign key), and
the suite proves the service has it. The generator does emit the declarations as metadata (`{Api}Invariants`, below), so
a service can apply them to its storage from one source.
