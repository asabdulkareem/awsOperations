using Microsoft.EntityFrameworkCore;
using S3Migrator.Models;

namespace S3Migrator.Data
{
    public class MigrationDbContext : DbContext
    {
        public MigrationDbContext(DbContextOptions<MigrationDbContext> options) : base(options) { }

        public DbSet<FileRecord> Files => Set<FileRecord>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<FileRecord>()
                .HasIndex(x => new { x.FileStorage, x.LibraryCode, x.Id, x.CreatedAt });
        }
    }
}
