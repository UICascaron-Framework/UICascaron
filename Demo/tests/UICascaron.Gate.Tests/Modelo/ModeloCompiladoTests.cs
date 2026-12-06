using UICascaron.Shell.Data;
using UICascaron.Shell.Data.Compilado;
using Microsoft.EntityFrameworkCore;
using UICascaron.Gate.Tests.Infraestructura;

namespace UICascaron.Gate.Tests.Modelo;

/// <summary>
/// P5 — El modelo compilado no se queda atrás. La app crea la base con SqlDeCreacion.Script (Data/Compilado/), que
/// genera scripts/modelo-compilado.sh. Si alguien cambia ContextoDelCascaron o Tablas.cs y no regenera, el cascarón
/// compila igual y crea el esquema VIEJO. Acá se compara el script versionado con el que EF arma hoy desde el modelo de
/// diseño (el mismo texto fuente, enlazado por tools/UICascaron.Shell.Diseno): una columna o un índice nuevos lo
/// cambian. Los interceptores, en cambio, ya los vigila el compilador (se corren de línea y el cascarón no compila).
/// </summary>
[TestFixture]
public class ModeloCompiladoTests
{
    [Test]
    public void El_sql_de_creacion_versionado_es_el_que_genera_el_modelo_actual()
    {
        var opciones = new DbContextOptionsBuilder<ContextoDelCascaron>().UseSqlite("Data Source=:memory:").Options;
        using var contexto = new ContextoDelCascaron(opciones);

        Assert.That(Normalizar(SqlDeCreacion.Script), Is.EqualTo(Normalizar(contexto.Database.GenerateCreateScript())),
            "Data/Compilado/ quedó atrás del modelo: correr scripts/modelo-compilado.sh y versionar el resultado.");
    }

    /// <summary>
    /// T1-4 (línea de base con E02) — Las consultas precompiladas castean el conversor de cada propiedad convertida al
    /// tipo que tenía en el modelo de diseño (p. ej. <c>EnumToNumberConverter&lt;EstadoDeFila, int&gt;</c>), pero el
    /// modelo compilado lo emite como <c>new ValueConverter&lt;…&gt;</c>. Si los tipos no coinciden, el cascarón compila
    /// y falla en el teléfono al leer la primera fila (InvalidCastException): así quedó el outbox sin enviar. Esta
    /// prueba lee los dos textos generados, porque las suites no corren el cascarón.
    /// </summary>
    [Test]
    public void Cada_conversor_que_castean_las_consultas_precompiladas_es_el_del_modelo_compilado()
    {
        var compilado = Repositorio.Ruta("src/UICascaron.Shell/Data/Compilado");
        var interceptores = File.ReadAllText(Path.Combine(compilado, "DbSqlite.EFInterceptors.ContextoDelCascaron.cs"));
        var modelo = string.Concat(Directory.GetFiles(compilado, "*EntityType.cs").Select(File.ReadAllText));

        var casteados = System.Text.RegularExpressions.Regex
            .Matches(interceptores, @"\(\((\w+Converter<[^()]*>)\)\(")
            .Select(m => m.Groups[1].Value)
            .Distinct()
            .ToList();
        var faltan = casteados.Where(tipo => !modelo.Contains($"converter: new {tipo}(", StringComparison.Ordinal)).ToList();

        Assert.That(faltan, Is.Empty,
            "Las consultas precompiladas castean conversores que el modelo compilado no crea: declarar el conversor " +
            "explícito en ContextoDelCascaron (HasConversion(new ValueConverter<…>(…))) y correr scripts/modelo-compilado.sh.");
    }

    /// <summary>Lo que el script de regeneración cambia de forma: renglones vacíos, sangría y fin de línea.</summary>
    private static string Normalizar(string sql) => string.Join('\n',
        sql.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
}
