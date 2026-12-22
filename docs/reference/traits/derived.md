# The `derived` trait

One of the [invariants across a collection](../invariants.md); the rules every trait follows are under
[common rules](../invariants.md#common-rules).

```yaml
x-matchmark-derived:
  balance:
    on: create        # create, update, or always
    value: request.opening
  total:
    on: always
    value: self.lines.map(l, l.quantity * l.unitPrice).sum()
```

**Built.** The Ledger derives an account's balance from its opening amount, which the independent agent had had to
write as owned code; `DerivedAndOrderTests` shows the twin computing a field and the suite catching a twin without the
declaration.

**Semantics.** The field's value is the CEL expression, evaluated over `request` (the request body), `self` (the
resource as stored, before the field is set) and `oldSelf` (on update, the resource before the change). `create` sets it
once; `update` sets it on each change; `always` does both. A derived field on a schema a request body also uses must be
`readOnly`, or a request could set it; if not, `MM027`, as for a field the schema doesn't have.

**Twin.** Computes the field as it stores the resource. Replaces owned code such as the Ledger's opening-to-balance
behaviour, which the independent agent wrote.

**Suite.** Checks each create's response: the field equals the expression over the request sent and the response's
other fields. Checked as `DerivedHolds`. **Built** for updates too: before a `PUT` or `PATCH` of a schema with a field derived `on:
update` (or `always`), the resource is read, and the change's response is checked against the expression with `oldSelf`
as it was (`{op}, {field} derived on update`).
