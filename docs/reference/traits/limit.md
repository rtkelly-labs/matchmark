# The `limit` trait

One of the [invariants across a collection](../invariants.md); the rules every trait follows are under
[common rules](../invariants.md#common-rules).

```yaml
x-matchmark-limit:
  max: 5
  scope: parent      # collection, parent, or principal
```

**Semantics.** At most `max` resources in the scope. The `max + 1`th create answers the violation status.

**Built.** `LimitTests` shows each scope in the twin and the suite catching a twin without the declaration.

**Twin.** Enforces: a create (a `POST`, or a `PUT` that creates) when the scope already holds `max` is refused. The twin
records each resource's scope as it's created: `parent` is the create's path values other than the resource's own id
(`/boards/1/pins` and `/boards/2/pins` are counted apart), and `principal` is the request's `Authorization` header, until
[scoped](scoped.md) gives principals a fuller meaning.

**Suite.** After a create succeeds, creates more with fresh values (so a unique key doesn't refuse them first) until one
is refused, which must happen within `max + 1`: `{op}, limit {max} reached`. A refusal with a status other than the
documented one is a warning. What it created, but not the case's own resource, is deleted after, so later cases still
have room; so the check needs a `DELETE` on the item path, and isn't run without one. Checked as `LimitEnforced`, with
workflows on.

**Generator.** `MM027` for a `max` below 1 or an unknown scope; `MM028` for a create that documents none of 409, 422,
400, unless the limit names its `status`. **Audit.** Rule `limit-exercised`: a limit above 50 isn't exercised (the cases
would be slow), so nothing checks the service keeps it.
