using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DataAccessLayer.Configurations;

public class IdempotencyRecordConfiguration : IEntityTypeConfiguration<IdempotencyRecord>
{
    public void Configure(EntityTypeBuilder<IdempotencyRecord> builder)
    {
        builder.ToTable("idempotency_records");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.UserId).HasColumnName("user_id");
        builder.Property(x => x.Scope).HasColumnName("scope").IsRequired();
        builder.Property(x => x.KeyHash).HasColumnName("key_hash").IsRequired();
        builder.Property(x => x.RequestHash).HasColumnName("request_hash").IsRequired();
        builder.Property(x => x.ResponseBody).HasColumnName("response_body").HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone");

        builder
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.UserId);

        // решение: длина ключа не ограничена, а btree-индекс не принимает длинные строки,
        // поэтому уникальность держим по SHA-256 ключа, а не по самому ключу.
        builder
            .HasIndex(x => new { x.UserId, x.Scope, x.KeyHash }, "UX_idempotency_records_user_scope_key")
            .IsUnique();

        builder
            .HasIndex(x => x.CreatedAt, "IX_idempotency_records_created_at")
            .IsCreatedConcurrently();
    }
}
