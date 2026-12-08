using DomiBase.Application.Query;

namespace DomiBase.UnitTests;

/// <summary>
/// The admin SQL console accepts one normal SQL statement (SELECT/DDL/DML) but rejects
/// multiple statements and dangerous session/file operations.
/// </summary>
public class ReadOnlySqlValidatorTests
{
    [Theory]
    [InlineData("SELECT 1")]
    [InlineData("select id, nombre from contactos where estado = 'nuevo' order by id limit 5")]
    [InlineData("WITH recientes AS (SELECT id FROM contactos) SELECT * FROM recientes")]
    [InlineData("SELECT 1;")]
    [InlineData("SELECT 'DROP TABLE contactos' AS texto")]
    [InlineData("CREATE TABLE clientes (id serial primary key, nombre text not null)")]
    [InlineData("ALTER TABLE clientes ADD COLUMN activo boolean DEFAULT true")]
    [InlineData("INSERT INTO clientes (nombre) VALUES ('Ana')")]
    [InlineData("UPDATE clientes SET nombre = 'Ana Maria' WHERE id = 1")]
    [InlineData("DELETE FROM clientes WHERE id = 1")]
    [InlineData("DROP TABLE clientes")]
    [InlineData("TRUNCATE contactos")]
    [InlineData("INSERT INTO contactos(nombre) VALUES ('x') RETURNING id")]
    public void TryValidate_AcceptsSingleStatements(string sql)
    {
        Assert.True(ReadOnlySqlValidator.TryValidate(sql, out var statement, out var error), error);
        Assert.NotEmpty(statement);
        Assert.DoesNotContain(";", statement, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("SELECT set_config('search_path', 'pg_catalog', false)")]
    [InlineData("SELECT pg_read_file('/etc/passwd')")]
    [InlineData("COPY contactos TO STDOUT")]
    [InlineData("DO $$ BEGIN END $$")]
    [InlineData("BEGIN; SELECT 1")]
    [InlineData("SET search_path = public")]
    public void TryValidate_RejectsDangerousOperations(string sql)
    {
        Assert.False(ReadOnlySqlValidator.TryValidate(sql, out _, out var error));
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("SELECT 1; DROP TABLE contactos")]
    [InlineData("SELECT 1; SELECT 2")]
    [InlineData("SELECT 1;;")]
    public void TryValidate_RejectsMultipleStatements(string sql)
    {
        Assert.False(ReadOnlySqlValidator.TryValidate(sql, out _, out var error));
        Assert.Contains("one SQL statement", error, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("SELECT /* inconcluso")]
    [InlineData("SELECT $$inconcluso")]
    public void TryValidate_RejectsEmptyOrUnterminatedInput(string sql)
    {
        Assert.False(ReadOnlySqlValidator.TryValidate(sql, out _, out _));
    }

    [Fact]
    public void TryValidate_RejectsOversizedStatement()
    {
        var sql = "SELECT '" + new string('a', ReadOnlySqlValidator.MaxSqlLength) + "'";
        Assert.False(ReadOnlySqlValidator.TryValidate(sql, out _, out var error));
        Assert.Contains("characters", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TryValidate_StripsTrailingSemicolonButKeepsLiterals()
    {
        Assert.True(ReadOnlySqlValidator.TryValidate(
            "SELECT 'a;b' AS valor; -- comentario", out var statement, out _));
        Assert.Equal("SELECT 'a;b' AS valor", statement);
    }
}
