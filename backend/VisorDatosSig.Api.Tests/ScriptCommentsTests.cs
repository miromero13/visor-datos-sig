using System.Text.RegularExpressions;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// T-SQL block comments nest: a "/*" inside a comment (for example a route written as /api/x/*) opens a second
/// comment and the batch fails with "Missing end comment mark". The first real SQL Server run found this in
/// 17_Cuadrillas.sql; this check runs without SQL Server so CI and local runs catch it.
/// </summary>
public class ScriptCommentsTests
{
    private static string ScriptsDirectory => DatabaseScriptPath.Find() ?? throw new InvalidOperationException("ScriptDatabase not found.");

    public static TheoryData<string> Scripts()
    {
        var data = new TheoryData<string>();
        foreach (var script in DatabaseScriptRunner.Scripts) data.Add(script);
        return data;
    }

    [Theory]
    [MemberData(nameof(Scripts))]
    public void Every_batch_closes_its_block_comments(string script)
    {
        var text = File.ReadAllText(Path.Combine(ScriptsDirectory, script));
        var batches = Regex.Split(text, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        for (var i = 0; i < batches.Length; i++)
        {
            Assert.True(ComentariosCerrados(batches[i]), $"{script}, lote {i + 1}: comentario /* sin cerrar (los comentarios de T-SQL se anidan).");
        }
    }

    /// <summary>Walks the batch like SQL Server: strings and line comments hide markers; block comments nest.</summary>
    private static bool ComentariosCerrados(string batch)
    {
        var nivel = 0;
        for (var i = 0; i < batch.Length; i++)
        {
            var c = batch[i];
            var siguiente = i + 1 < batch.Length ? batch[i + 1] : '\0';
            if (nivel > 0)
            {
                if (c == '/' && siguiente == '*') { nivel++; i++; }
                else if (c == '*' && siguiente == '/') { nivel--; i++; }
                continue;
            }
            if (c == '/' && siguiente == '*') { nivel = 1; i++; }
            else if (c == '-' && siguiente == '-') { while (i < batch.Length && batch[i] != '\n') i++; }
            else if (c == '\'')
            {
                i++;
                while (i < batch.Length && !(batch[i] == '\'' && (i + 1 >= batch.Length || batch[i + 1] != '\''))) i += batch[i] == '\'' ? 2 : 1;
            }
        }
        return nivel == 0;
    }
}
