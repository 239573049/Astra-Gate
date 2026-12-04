using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace Astra.Data;

/// <summary>
/// Non-boxing SQLite parameter value (NULL, TEXT, INTEGER, or REAL) for <see cref="RowInserter{T}"/>.
/// Unsupported CLR types fail to compile at the column-list lambda rather than throwing at insert time;
/// booleans and 32-bit integers widen to SQLite INTEGER (0/1 for booleans).
/// </summary>
[Union]
internal readonly struct SqlArg : IUnion
{
    private enum Kind : byte
    {
        Null,
        Text,
        Integer,
        Real,
    }

    private readonly Kind _kind;
    private readonly string? _text;
    private readonly long _integer;
    private readonly double _real;

    public SqlArg(string value)
    {
        if (value is null)
        {
            _kind = Kind.Null;
            return;
        }
        _kind = Kind.Text;
        _text = value;
    }

    public SqlArg(long value)
    {
        _kind = Kind.Integer;
        _integer = value;
    }

    public SqlArg(double value)
    {
        _kind = Kind.Real;
        _real = value;
    }

    public bool HasValue => _kind != Kind.Null;

    public object? Value => _kind switch
    {
        Kind.Text => _text,
        Kind.Integer => _integer,
        Kind.Real => _real,
        _ => null,
    };

    public bool TryGetValue([NotNullWhen(true)] out string? value)
    {
        if (_kind == Kind.Text)
        {
            value = _text!;
            return true;
        }
        value = null;
        return false;
    }

    public bool TryGetValue(out long value)
    {
        if (_kind == Kind.Integer)
        {
            value = _integer;
            return true;
        }
        value = 0;
        return false;
    }

    public bool TryGetValue(out double value)
    {
        if (_kind == Kind.Real)
        {
            value = _real;
            return true;
        }
        value = 0;
        return false;
    }

    public static implicit operator SqlArg(string? value) => value is null ? default : new(value);
    public static implicit operator SqlArg(long value) => new(value);
    public static implicit operator SqlArg(long? value) => value is { } v ? new(v) : default;
    public static implicit operator SqlArg(int value) => new((long)value);
    public static implicit operator SqlArg(int? value) => value is { } v ? new((long)v) : default;
    public static implicit operator SqlArg(bool value) => new(value ? 1L : 0L);
    public static implicit operator SqlArg(bool? value) => value is { } v ? new(v ? 1L : 0L) : default;
    public static implicit operator SqlArg(double value) => new(value);
    public static implicit operator SqlArg(double? value) => value is { } v ? new(v) : default;
}

/// <summary>
/// Inserts many rows with one statement, bound by ordinal on the caller's connection and transaction. Binding by
/// name scans the statement's parameter list for every value on every row (60 columns for a request). The column
/// list is the single source of both SQL and ordinals. Column getters return <see cref="SqlArg"/>, so only the
/// storage types SQLite accepts compile; timestamps must first go through <see cref="DateTimeOffsetHandler.ToStorage"/>.
/// No connection or statement is retained across batches, and every parameter, including NULL, is rebound on every row.
/// </summary>
internal sealed class RowInserter<T>(string table, IReadOnlyList<(string Column, Func<T, SqlArg> Value)> columns)
{
    public string Sql { get; } =
        $"INSERT INTO {table}({string.Join(", ", columns.Select(c => c.Column))}) VALUES ({string.Join(", ", columns.Select(c => "@" + c.Column))})";

    public Task InsertAsync(SqliteConnection conn, SqliteTransaction tx, IEnumerable<T> rows, CancellationToken ct)
    {
        if (tx.Connection != conn) throw new InvalidOperationException("The insert requires an active transaction on its connection.");
        ct.ThrowIfCancellationRequested();
        var handle = conn.Handle!;
        var result = raw.sqlite3_prepare_v2(handle, Sql, out var statement);
        using (statement)
        {
            SqliteException.ThrowExceptionForRC(result, handle);
            foreach (var row in rows)
            {
                ct.ThrowIfCancellationRequested();
                for (var i = 0; i < columns.Count; i++)
                {
                    var ordinal = i + 1;
                    result = columns[i].Value(row) switch
                    {
                        null => raw.sqlite3_bind_null(statement, ordinal),
                        string value => raw.sqlite3_bind_text(statement, ordinal, value),
                        long value => raw.sqlite3_bind_int64(statement, ordinal, value),
                        double value => raw.sqlite3_bind_double(statement, ordinal, value),
                    };
                    SqliteException.ThrowExceptionForRC(result, handle);
                }
                SqliteException.ThrowExceptionForRC(raw.sqlite3_step(statement), handle);
                SqliteException.ThrowExceptionForRC(raw.sqlite3_reset(statement), handle);
            }
        }
        return Task.CompletedTask;
    }
}
