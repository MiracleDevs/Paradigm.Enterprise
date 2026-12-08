# RFC: Streamed Stored Procedure Results and Table Writers

- **RFC ID**: 2026-12-02-streamed-stored-procedures-table-writers
- **Status**: Draft
- **Author(s)**: Paradigm maintainers, prepared with Codex
- **Created**: 2026-12-02
- **Last Updated**: 2026-12-02
- **Analysis baseline**: local framework source at `55f6728`

## Summary

Add `ExecuteStreamedAsync` to the typed stored-procedure callers and forward-only writing methods to `ITableWriterService`. Applications should be able to map database rows through the registered mappers and write a complete CSV without collecting the result rows or serialized document in memory. The same contracts should support other sequential consumers, including file and blob delivery.

The proposal adds APIs alongside the existing buffered operations. It standardizes cancellation, connection and reader lifetime, single-pass consumption, and destination ownership. It also proposes an incremental table-writer session for applications that already consume rows through a callback. This RFC proposes contracts for review; it does not approve implementation or change existing runtime behavior.

## Motivation

Report grids need bounded pages, while an export normally needs every row matching the same filters and authorization scope. Repeated page requests add network round trips, can repeat expensive aggregation, and can drift as data changes. Loading every row into a list before writing a file avoids the round trips but makes application memory grow with the dataset.

Applications can currently implement a specialized reader callback on a typed SP caller and feed a small CSV formatter. That preserves the framework boundary, but each application must solve reader disposal, cancellation, row mapping, output completion, and error handling again. Shared APIs would remove that repeated infrastructure without moving report SQL, authorization, localization, or download policy into the framework.

### Current implementation

| Area | Observed behavior | Consequence |
| --- | --- | --- |
| [SQL Server SP execution](../../src/Paradigm.Enterprise.Data.SqlServer/StoredProcedures/StoredProcedureBase.cs) | The base owns command execution and exposes a protected reader callback. Its current public execution methods have no cancellation token. | A local callback can consume rows incrementally, but application code must supply the consumption and failure cleanup behavior. Initial command execution cannot receive request cancellation through this contract. |
| [Typed result callers](../../src/Paradigm.Enterprise.Data.SqlServer/StoredProcedures/ResultStoredProcedureBase.cs) | Callers support one through sixteen mapped result sets, commonly including `List<T>`. | List-shaped results are materialized before returning. Existing mapper registration should be reused by streaming APIs. |
| [Table writer service](../../src/Paradigm.Enterprise.Services.TableReader/TableWriterService.cs) and [parameters](../../src/Paradigm.Enterprise.Services.TableReader/Models/TableWriterParameters.cs) | Input is `IEnumerable<T>`. Stream writes rewind the destination with `Seek(0, Begin)`. Byte writes use a `MemoryStream` and return a complete array. | A lazy synchronous input can avoid a full row collection, but asynchronous input and non-seekable output have no direct contract. Byte output remains buffered by design. |
| [CSV writer](../../src/Paradigm.Enterprise.Services.TableReader/Writers/Csv/CsvTableWriter.cs) | Writes rows incrementally from a synchronous enumerator, with asynchronous output calls. The acquired input enumerator is not explicitly disposed. | It already provides useful serialization mechanics, but needs a cancellation-aware asynchronous input path and reliable enumerator disposal. |
| [XML writer](../../src/Paradigm.Enterprise.Services.TableReader/Writers/Xml/XmlTableWriter.cs) | Inspects the first record, then obtains another enumerator for the document. | A database-backed sequence can execute twice. A one-shot source cannot safely use this path. |
| [Excel writer](../../src/Paradigm.Enterprise.Services.TableReader/Writers/Xls/XlsTableWriter.cs) | Builds an `XLWorkbook` before saving. | Writing to a stream does not establish bounded workbook memory. |

These observations distinguish synchronous lazy input, asynchronous row input, incremental output, and fully buffered byte output. An async method name alone does not establish any of those memory guarantees.

## Detailed Design

### Stored-procedure API

Expose a row-only stream on the typed parameter callers and compatible typed result callers. The following declarations are proposed signatures, rather than existing APIs:

```csharp
public IAsyncEnumerable<TRow> ExecuteStreamedAsync<TRow>(
    DbConnection connection,
    TParameters parameters,
    IUnitOfWork? unitOfWork = null,
    CancellationToken cancellationToken = default);

public Task ExecuteStreamedAsync<TMetadata, TRow>(
    DbConnection connection,
    TParameters parameters,
    Func<TMetadata, IAsyncEnumerable<TRow>, CancellationToken, Task> consume,
    IUnitOfWork? unitOfWork = null,
    CancellationToken cancellationToken = default);
```

The row-only overload reads the first result set. The second overload supports the common report shape of one metadata record followed by a streamed row set. It materializes only that bounded metadata record and keeps the row stream inside the callback's execution scope. A missing or multiple-record metadata result is a contract error for this overload. Empty row sets are valid.

Resolve parameter and row mappers through the existing factories. Where a caller declares its result types, reject an incompatible requested row type before command execution. Keep the adapter's procedure naming, timeout, parameter directions, transaction enlistment, and exception behavior. Place the resource-management loop in one adapter implementation rather than copying it into each result-arity forwarding method.

The initial streaming contract supports one streamed result set, optionally preceded by one metadata record. Existing arbitrary multi-result tuple methods remain available. Unexpected additional result sets must have an explicit documented policy; the proposed default is to reject them after complete consumption instead of silently dropping data. Output and return-value parameters are unavailable until execution finishes and the reader closes; an early stop must not imply that they are complete.

### Enumeration, cancellation, and ownership

The returned row-only sequence is cold: opening the connection and executing the command occur on first enumeration, and each subsequent enumeration executes a new command. Concurrent enumeration on the same connection is unsupported. An application must consume the sequence while its repository, context, connection, and any transaction remain in scope. Repository contracts expose domain rows, not `DbConnection` or data readers.

The callback's row stream is single-use and valid only while its callback is active. Retaining it or enumerating it after the callback returns fails clearly. The implementation must not start a background producer or buffer an unbounded queue. Reading the next row waits for the consumer to request it. A slow output therefore slows database consumption naturally.

Pass cancellation to connection opening, command execution, result-set advancement, row reads, and consumers. Combine the method token with the async-enumerator token so `.WithCancellation(...)` works as expected. Cancellation cannot be implemented only as a check between rows or as `WaitAsync` around an operation that continues running against disposed resources.

Dispose commands, readers, parameter-mapping resources, and enumerators on completion, cancellation, mapping failure, consumer failure, and early `break`. The connection remains caller-owned and is never disposed by the caller base. For the new API, close a connection that it opened, and leave an already-open connection open. An active Unit of Work transaction retains ownership and is neither committed nor rolled back by enumeration. This explicit ownership rule applies only to the new methods; existing adapter-specific close behavior is not changed implicitly.

Provider cancellation capabilities differ. Each supported adapter must document and test how quickly its driver releases an interrupted command. Unsupported cancellation must be explicit. Do not silently replace asynchronous database reads with synchronous enumeration or `Task.Run`. Early termination does not undo side effects already executed by a routine; applications should use read-only routines for ordinary exports.

Row streaming does not automatically permit `CommandBehavior.SequentialAccess`. Existing generated mappers can read columns in a different order from their database ordinals. Enable sequential field access only after proving mapper compatibility. The initial guarantee bounds the number of retained rows; individual large fields and the database's own sort, aggregation, and temporary storage remain separate resource costs.

### Table-writer API

Add a distinct forward-only method so its destination-position behavior is clear:

```csharp
public Task WriteStreamedAsync<T>(
    Stream targetStream,
    AsyncTableWriterParameters<T> parameters,
    CancellationToken cancellationToken = default);

public ValueTask<ITableRowWriter<T>> CreateStreamedWriterAsync<T>(
    Stream targetStream,
    TableWriterDefinition<T> definition,
    CancellationToken cancellationToken = default);

public interface ITableRowWriter<in T> : IAsyncDisposable
{
    ValueTask WriteRowAsync(T row, CancellationToken cancellationToken = default);

    ValueTask CompleteAsync(CancellationToken cancellationToken = default);
}
```

`AsyncTableWriterParameters<T>` contains an `IAsyncEnumerable<T> Data` and a `TableWriterDefinition<T> Definition`. The definition contains the existing format, header, column-name, value-extraction, and format-configuration concerns without a data source. These are new types; preserve the existing `TableWriterParameters<T>.Data` type and existing overloads.

`WriteStreamedAsync` creates a row writer, enumerates the input exactly once with cancellation, writes each row, and calls `CompleteAsync` only after successful source exhaustion. It disposes the enumerator and writer in every exit path. The incremental session supports an existing SP callback without an async-to-sync bridge, a collection, or a producer queue.

New streaming methods require a writable destination and never inspect or alter its position, seek, rewind, or close it. Buffering is fixed-size apart from the current row, column values, and bounded schema information. Explicit headers allow an empty source to produce a header-only CSV. If column inference is requested, retain only the first row and then continue with the same enumerator. Validate supplied header counts and subsequent row counts without enumerating the source again.

`CompleteAsync` writes required closing structure and flushes the configured buffer. After completion or a failed write, another row write is invalid. Completion is idempotent, and concurrent writes are unsupported. Disposal releases writer resources and leaves the destination open; it must not report a failed or abandoned document as successfully complete. Preserve the original source/write exception if cleanup also fails, with cleanup failures available to diagnostics.

### Supported formats and serialization

The first implementation should guarantee bounded row memory for CSV. XML can implement the same contract once it uses one pass and writes closing elements only after successful enumeration. `Xls` must fail before consuming data when selected through a streaming API until a genuinely incremental workbook implementation exists. Keep the current ClosedXML path available through the existing buffered methods. JSON output remains outside this proposal's initial scope.

Preserve delimiter, newline, quoting, null, and header behavior deliberately. CSV conformance tests must cover quotes, delimiters, CR/LF, Unicode, and backslashes. The existing writer doubles its configured escape character inside quoted fields; do not assume its output is byte-identical to every external CSV consumer. Review that behavior before sharing an encoding core with the new methods, and avoid silently changing existing output under a streaming feature.

Applications continue to select columns, localized headings, and numeric/date formats. Use invariant raw numeric representations when a data export requires them. CSV quoting alone does not prevent spreadsheet formulas: applications must neutralize untrusted text deliberately, without changing legitimate numeric values. Existing formula-handling behavior must not change implicitly through the new API.

Encoding and BOM behavior must be explicit and tested. The proposed new CSV default is UTF-8 without a BOM, with an opt-in BOM setting for spreadsheet-oriented consumers. Keep the existing entry points' observed defaults unchanged. New writers must not flush after every cell or row by default; use a bounded buffer and flush at completion or an explicit caller checkpoint.

### Composition

An application can connect a repository stream to a writer without materialization. The following code illustrates the proposed contracts:

```csharp
IAsyncEnumerable<CatalogRow> rows = repository.StreamCatalogAsync(query, token);

await tableWriter.WriteStreamedAsync(
    destination,
    new AsyncTableWriterParameters<CatalogRow>
    {
        Data = rows,
        Definition = new TableWriterDefinition<CatalogRow>
        {
            Format = TableFileTypes.Csv,
            IncludeHeader = true,
            ColumnNames = ["Code", "Quantity"],
            GetColumnValues = row =>
                [row.Code, row.Quantity.ToString(CultureInfo.InvariantCulture)]
        }
    },
    token);
```

A metadata-and-rows SP callback can instead open one `ITableRowWriter<T>`, compare consumed row counts with its metadata, write each mapped row, and complete only after the report succeeds. The application owns that count check because the framework cannot infer the meaning of a report's metadata fields.

Keep Data and TableReader independent. Data supplies mapped rows; TableReader consumes typed objects and streams. Providers own authorization and use-case orchestration. Controllers own HTTP headers and delivery. No Data-to-TableReader package reference, SQL text in TableReader, or HTTP dependency in Data is required.

### Delivery and resource limits

Directly writing to an HTTP response can send partial bytes before a later database or serialization error. The framework cannot retract them. Applications that require a complete downloadable artifact should spool to a temporary file or suitable storage, publish it only after success, and delete it on cancellation, failure, and completion. The framework writer should work with either strategy without choosing one.

Streaming limits application row/file memory; it does not cap query CPU, SQL temporary storage, output size, transaction duration, or connection-pool occupancy. Applications retain responsibility for query design, export concurrency, deadlines, storage limits, access control, and download caching. A slow direct download keeps its database reader open; spooling releases the reader before the client download but consumes temporary storage proportional to file size. Do not log row values, connection strings, or exported data in framework diagnostics.

## Alternatives Considered

| Approach | Benefit | Reason for the proposed contracts |
| --- | --- | --- |
| Collect results with `ToList` and call the existing writer | Small application change and existing format support | Retains all rows and can retain another complete output buffer. Useful for small, explicitly bounded datasets. |
| Request every report page | Keeps each response bounded | Repeats queries and round trips and does not provide one coherent report result. |
| Lazy `IEnumerable<T>` passed to the current CSV service | Already writes rows incrementally | Requires synchronous source enumeration and seekable output; does not expose cancellation and reliable source disposal as a complete contract. |
| Application-specific reader callbacks and formatters | Can meet immediate requirements with installed APIs | Duplicates lifecycle and serialization infrastructure across consumers. Remains a practical compatibility path before the new package release. |
| Channel or blocking async-to-sync adapter | Connects incompatible APIs | Adds producer lifetime, buffering, and exception complexity that native async consumption avoids. |
| Export directly from database SQL | Centralizes output production | Couples quoting, localization, encoding, and delivery to the database rather than the table-writing boundary. |

## Testing Strategy

Test the SP lifecycle with instrumented connections, commands, readers, and mappers. Assert no execution before enumeration, one command per enumeration, one mapped row per advancement, and no full result collection. Cover empty results, metadata cardinality, incompatible mapping, unexpected result sets, consumer failure, and early exit. Verify connection state and transaction ownership on every path, including a failure during connection opening or command execution.

Use provider integration tests for SQL Server, PostgreSQL, MySQL, and Oracle before claiming support for each adapter. Test cancellation before opening, during command execution, between rows, and during result-set changes. After cancellation, verify that the reader is released and a subsequent command can use the connection or pool normally. Verify supported parameter types, mapper behavior, procedure timeouts, and active Unit of Work participation without adding commits.

Test table writers with a non-seekable destination, an async source that throws if enumerated twice, and a source that records enumerator disposal. Cover empty and single-row sources, inferred and explicit headers, malformed column counts, formatting failure, write failure, cancellation, invalid format selection, session completion, destination ownership, and CSV round trips. XML requires proof of one-pass enumeration; Excel streaming selection must fail before opening the source. Compare existing buffered output against compatibility fixtures.

Benchmark the combined pipeline at increasing row counts with fixed row widths, including a deliberately slow consumer. Record peak managed heap, allocation rate, duration, database command count, and connection holding time. Total allocations may grow with rows, but retained managed memory should remain bounded by buffers and row size. Test large individual fields separately. Avoid fragile timing or GC thresholds in ordinary unit tests; keep reproducible benchmark settings and compare against both the buffered path and the legacy synchronous CSV writer.

## Rollout Plan

1. Review the public signatures, metadata shape, connection ownership, and supported format/provider matrix with maintainers.
2. Implement common lifecycle tests and adapter execution paths, reusing registered mappers. Add generator and CLI coverage for streamed row types and typed caller discovery.
3. Add CSV streaming and the incremental row-writer session. Add XML only when its one-pass behavior is verified. Keep unsupported formats explicit.
4. Publish additive package APIs with examples, XML documentation, and migration guidance. Preserve existing buffered methods, destination rewinding, and output behavior.
5. Migrate one reporting application, compare complete row counts and resource behavior, and remove its local compatibility formatter/callback only after equivalent behavior is verified. Adopt in other applications through separate scoped package updates.

Adding members to `ITableWriterService` can break external implementations even if existing callers continue compiling. Before publication, choose either default interface implementations that fail clearly when unsupported or a capability interface implemented by `TableWriterService`. Do not describe abstract interface additions as fully binary-compatible. Existing services and mocks need explicit coverage for the selected strategy.

## Dependencies

Use the existing target frameworks, ADO.NET providers, Unit of Work, mapper factories, and table-writing dependencies. `IAsyncEnumerable<T>`, `ValueTask`, cancellation tokens, and streams require no new package at the current targets. No provider or spreadsheet-library upgrade is implied by this proposal.

The stored-procedure generator and CLI must recognize row types used by the new caller methods without treating `IAsyncEnumerable<T>`, callback delegates, or raw data readers as JSON response contracts. Application-specific API/client generation remains governed by each consuming repository.

## Open Questions

- Should the metadata-and-rows callback overload ship with the initial row-only API, or follow after the first adapter validation? Existing paginated report routines need it to avoid discarding metadata or changing SQL solely for export.
- Should typed streaming use forwarding methods on existing result callers or a dedicated streamed-result base that makes the row type statically explicit? Prefer an approach that preserves generated mapper discovery and avoids repeated result-arity loops.
- Should all four adapters ship together, or should capability availability be documented per package until each driver's cancellation and result-set behavior is verified?
- Should the writer methods use default interface implementations or a new capability interface to preserve external `ITableWriterService` implementations?
- Should XML join the initial CSV release? ClosedXML-based Excel remains explicitly buffered until a separate implementation is approved.
- What public encoding/BOM configuration should new CSV methods expose without changing existing output? Is a separate shared fix needed for legacy enumerator disposal and escape behavior?

## References

- [RFC process](README.md) and [RFC template](template.md).
- [Data access](../data.md), [database providers](../data-providers.md), and [transactions](../guides/transactions.md).
- [Table files](../table-reader.md) and [code generation](../code-generator.md).
- [SQL Server caller implementation](../../src/Paradigm.Enterprise.Data.SqlServer/StoredProcedures/StoredProcedureBase.cs) and [reader mapper factory](../../src/Paradigm.Enterprise.Data/StoredProcedures/Mappers/DataReaderMapperFactory.cs).
- [Table writer service contract](../../src/Paradigm.Enterprise.Services.TableReader/ITableWriterService.cs) and [current CSV writer](../../src/Paradigm.Enterprise.Services.TableReader/Writers/Csv/CsvTableWriter.cs).
- [Motivating report-export change](https://github.com/MiracleDevs/timetracker-v2/pull/37), which uses the installed typed SP reader callback and a bounded application formatter until reusable APIs are available.
