# The `scoped` trait

One of the [invariants across a collection](../invariants.md); the rules every trait follows are under
[common rules](../invariants.md#common-rules).

```yaml
x-matchmark-scoped:
  by: principal     # the security principal that created the resource
  visible: owner    # owner (default): others can't list, read or change it
```

**Semantics.** A resource belongs to the principal whose credential created it. Others don't see it in lists, and get
the scoped status when they read, change or delete it.

**Built.** `ScopedTests` shows the twin and the suite; `SessionTests` mints a second principal in a hosted session.

**The principal** is the credential a request presents where the spec's first security scheme says (an API key's
header, query parameter or cookie), else its `Authorization` header. The same principal is what a `limit` with
`scope: principal` counts by.

**Twin.** Records the creating principal and filters by it: another principal's read, change or delete is answered as
if the resource weren't there (the first of 404, 403 the operation documents), and lists leave it out. Seeded resources
belong to no one, so everyone sees them. In [sessions](../sessions.md), each session's token is a principal; a session
mints a second principal for a test with `POST /__fake/sessions/{id}/principals` (Q47), `MatchmarkSession.AddPrincipalAsync()`
in .NET.

**Suite.** Needs two credentials (`RegressionOptions.Principals`, `matchmark regress --principal <header>` twice, Q47):
the first is sent with every request that doesn't set that header itself. After a create as the first, the second
lists (the resource mustn't be in it), then reads, changes (with the create's body) and deletes it (each must be
refused; a refusal with another status than documented is a warning, a 400 or 422 to the change is accepted); then the
first reads it, and it must still be there. Checked as `ScopeHolds`. Without two principals, each scoped create is a
warning that the scope went unchecked: a gap, not a pass.

**Generator.** `MM027` for a `by` other than `principal` or a `visible` other than `owner` (the only values so far);
`MM028` for an item read of the scoped schema that documents neither 404 nor 403, unless the scope names its `status`.
