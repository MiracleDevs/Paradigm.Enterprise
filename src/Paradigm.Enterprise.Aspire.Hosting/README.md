# Paradigm.Enterprise.Aspire.Hosting

Reusable local .NET Aspire composition helpers for Paradigm applications. The package loads a repository-root `.env` file without overwriting process values and provides managed or external SQL Server, PostgreSQL, MySQL, Oracle, Azure Storage emulator, Redis, and existing JavaScript-client recipes.

Use `AddParadigmMySqlDatabase(ParadigmMySqlDatabaseOptions)` and
`AddParadigmOracleDatabase(ParadigmOracleDatabaseOptions)` for MySQL and Oracle.
Managed mode creates a persistent server container, a named data volume, a secret
password parameter, and a database. `WithParadigmInfrastructure` supplies the
configured connection name and waits for database readiness. External mode adds
only a connection-string reference; it does not create containers, passwords,
volumes, schema publication, or bootstrap tasks. These recipes use the official
Aspire hosting integrations; application schema publication remains separate.

`WithParadigmInfrastructure` supports resources with environment and readiness
capabilities, including executable resources used by Aspire 17's .NET hosting
integration. `WithOptionalSettings` and `WithOptionalSecrets` also preserve the
consumer's concrete builder type. Existing `ProjectResource` overloads remain
available for compatibility. JavaScript clients can reference any API resource
that supports service discovery.

`AddParadigmJavaScriptClient` accepts an existing JavaScript client directory, its package run script, fixed or dynamic port options, one or more API references, and optional API-start waiting. It works with frameworks such as Angular and React, but does not generate client code or own proxy rules.

Application AppHosts retain project references, schema assets, ports, API settings, client proxy rules, and deployment policy. The package is intended for local orchestration and integration testing.
