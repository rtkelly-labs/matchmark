# The sample service

How the Pet Store sample (`Matchmark.Sample`) stores its data, seeds it for tests, and asserts on it. [PETSTORE.md](../../PETSTORE.md)
walks through the sample end to end.

## Storage and seed scenarios

Pets are stored in SQLite through EF Core 10. `PetRecord` is the table and the generated `Pet` is the API: the spec
owns one, the database the other. Names are unique, ignoring case (a `NOCASE` collation and a unique index). The
oneOf `details` are stored as the same JSON the API uses.

The starting data is a **seed scenario**, chosen by name with `PetStore:Seed` and run through EF Core's `UseSeeding`
and `UseAsyncSeeding` when the database is created:

| Scenario | Data | Used for |
|---|---|---|
| `Empty` | no pets | creating, validation, upserting a new id |
| `Demo` (the default) | Rex (dog), Tom (cat, 7 lives), Bella (dog, adopted) | reads, conflicts, deletes |
| `Crowded` | 150 pets | `listPets`' default page of 100 |

Adding a scenario is one class deriving from `SeedScenario`, registered in `AddPetStoreDatabase`. The connection
string is `ConnectionStrings:PetStore`, with `Data Source=petstore.db` as the default. Tests use `PetStoreApp(seed)`,
which gives each test its own shared in-memory database (`Mode=Memory;Cache=Shared`, held open by `SqliteKeepAlive`).
The schema comes from `EnsureCreated`; a real service would use migrations, and those run the same seeding.

## Assertions

The tests use [AwesomeAssertions](https://awesomeassertions.org) 9.6, the Apache-2.0 fork of FluentAssertions, which
needs a commercial licence from v8. One setting matters: AwesomeAssertions compares a member by its declared type by
default, so a difference inside a oneOf member such as `PetDetails` passes `BeEquivalentTo` silently.
`AssertionSetup.cs` switches the test assembly to runtime member types.

The first version of this prototype used FluentCheck 0.1.0. It was dropped because its deep comparisons report actual
and expected the wrong way round and almost none of its assertions chain.
