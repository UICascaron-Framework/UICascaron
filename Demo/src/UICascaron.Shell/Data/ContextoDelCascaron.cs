using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace UICascaron.Shell.Data;

/// <summary>El DbContext de EF Core para las tablas del cascarón. Sólo lo usa <see cref="DbSqlite"/>.</summary>
public sealed class ContextoDelCascaron(DbContextOptions<ContextoDelCascaron> opciones) : DbContext(opciones)
{
    public DbSet<FilaDeOutbox> Outbox => Set<FilaDeOutbox>();
    public DbSet<FilaDeDocumento> Documentos => Set<FilaDeDocumento>();
    public DbSet<FilaDeDefinicion> Definiciones => Set<FilaDeDefinicion>();
    public DbSet<FilaDeVersionDeContenido> VersionesDeContenido => Set<FilaDeVersionDeContenido>();
    public DbSet<FilaDeConfiguracion> Configuracion => Set<FilaDeConfiguracion>();
    public DbSet<FilaDeAjuste> Ajustes => Set<FilaDeAjuste>();

    protected override void OnModelCreating(ModelBuilder modelo)
    {
        modelo.Entity<FilaDeOutbox>(t =>
        {
            t.ToTable("outbox");
            t.HasKey(f => f.Id);
            t.HasIndex(f => f.ClaveIdempotencia).IsUnique();     // P5 — clave de idempotencia única
            t.HasIndex(f => new { f.Estado, f.ProximoIntentoEn });
            // T1-4 (línea de base con E02) — El conversor va explícito y del tipo base. Con HasConversion<int>() EF elige
            // EnumToNumberConverter, la consulta precompilada (--precompile-queries) castea el conversor a ese tipo, y el
            // modelo compilado lo emite como ValueConverter<EstadoDeFila, int>: con una fila en el outbox, el cast
            // fallaba (InvalidCastException en el sincronizador) y nada salía. Lo vigila Gate.Tests (ModeloCompiladoTests).
            t.Property(f => f.Estado).HasConversion(new ValueConverter<EstadoDeFila, int>(v => (int)v, v => (EstadoDeFila)v));
        });

        modelo.Entity<FilaDeDocumento>(t =>
        {
            t.ToTable("documentos");
            t.HasKey(d => new { d.Coleccion, d.Id });
        });

        modelo.Entity<FilaDeDefinicion>(t =>
        {
            t.ToTable("definiciones");
            t.HasKey(d => new { d.EncuestaId, d.Version });
        });

        modelo.Entity<FilaDeVersionDeContenido>(t =>
        {
            t.ToTable("version_contenido");
            t.HasKey(v => v.Id);
        });

        modelo.Entity<FilaDeConfiguracion>(t =>
        {
            t.ToTable("configuracion");
            t.HasKey(c => c.Clave);
        });

        // ADR-0005 — La tabla «ajustes», con la clave (dueño, clave); el esquema 2 la suma a una base del esquema 1.
        modelo.Entity<FilaDeAjuste>(t =>
        {
            t.ToTable("ajustes");
            t.HasKey(a => new { a.Dueno, a.Clave });
        });
    }
}
