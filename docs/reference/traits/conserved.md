# The `conserved` trait

One of the [invariants across a collection](../invariants.md); the rules every trait follows are under
[common rules](../invariants.md#common-rules).

```yaml
x-matchmark-conserved:
  - total: balance                       # a numeric field, decimal strings included
    except: [openAccount, closeAccount]  # operations that may change it
```

**Semantics.** Over the whole collection, the sum of the field is the same before and after every successful operation
not listed in `except`. A ledger's transfers conserve money; opening an account doesn't. Reads count: a service may do
deferred work when it's next looked at (the Ledger settles a transfer when it's read).

**Built.** The Ledger declares its balances conserved except by `openAccount`; `LedgerTests` injects settlement that
debits without crediting, and the suite catches it. `ConservedTests` shows the twin and the suite on a smaller spec.

**Twin.** Checks only. Which resources change, and by how much, is the operation's business logic, so it stays owned
code; the twin answers 500, naming the trait and the totals, when an owned behaviour's success breaks the total, so a
wrong behaviour is caught in the twin's own tests. What the twin infers itself never moves a total.

**Suite.** With workflows on, reads the total before and after each successful case and each links workflow (from its
first step to its last, so deferred work is inside it) whose operations aren't excepted. A failed call isn't checked.
The total is read through the collection's list, when it has an unpaged one; otherwise resource by resource, over the
ones the run has seen created or referred to (the Ledger has no list of accounts; its transfers' `from` and `to`, declared
as [references](references.md), name them). Checked as `TotalConserved`. A paged list is walked whole, page by page. In an Arazzo
workflow the total is read before and after each step whose operation isn't excepted, so a workflow that opens the
accounts it moves money between is still checked, and the finding names the step.

**Generator.** `MM027` for a total field the schema doesn't have, one that isn't a number or a string (decimal strings
count), or an operation in `except` the spec doesn't have.
