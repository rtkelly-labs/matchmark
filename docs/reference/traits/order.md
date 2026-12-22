# The `order` trait

One of the [invariants across a collection](../invariants.md); the rules every trait follows are under
[common rules](../invariants.md#common-rules).

```yaml
# on a list operation, e.g. paths./pets.get
x-matchmark-order:
  by: [createdAt desc, id]   # fields, each asc (default) or desc; ties broken by the next
```

**Semantics.** The list is sorted by the fields in order. A sort parameter the operation takes (`?sort=name`) overrides
it, when the parameter's values are field names.

**Built.** The Pet Store lists pets in id order. **Twin.** Sorts lists by the declared fields (numbers as numbers,
strings ordinally, missing values first). **Suite.** Checks every list response is in the declared order: an array body,
or the first array property of an object body. Checked as `ListOrdered`. **Built:** the paging walk checks that each page continues
the one before (`paging {op}, across pages`), and a `sort`, `orderBy` or `order_by` query parameter overrides the order:
its value names fields, `-field` or `field desc` for descending, several joined by commas. The twin sorts by it, and the
suite checks each list against the order its request asked for. `MM027` reports an order field the items don't have.
