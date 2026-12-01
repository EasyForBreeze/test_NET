using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DataAccessLayer.Configurations;

public class WaitlistEntryConfiguration : IEntityTypeConfiguration<WaitlistEntry>
{
    public void Configure(EntityTypeBuilder<WaitlistEntry> builder)
    {
        builder.ToTable("waitlist_entries", table =>
        {
            table.HasCheckConstraint("CK_waitlist_entries_seats_positive", "seats > 0");
            table.HasCheckConstraint("CK_waitlist_entries_status", "status IN ('waiting', 'cancelled', 'promoted')");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.UserId).HasColumnName("user_id");
        builder.Property(x => x.ClassId).HasColumnName("class_id");
        builder.Property(x => x.Seats).HasColumnName("seats");
        builder.Property(x => x.Status).HasColumnName("status").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.ResolvedAt).HasColumnName("resolved_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.EnrollmentId).HasColumnName("enrollment_id");

        builder
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.UserId);

        builder
            .HasOne(x => x.Class)
            .WithMany()
            .HasForeignKey(x => x.ClassId);

        builder
            .HasOne(x => x.Enrollment)
            .WithMany()
            .HasForeignKey(x => x.EnrollmentId)
            .OnDelete(DeleteBehavior.SetNull);

        builder
            .HasIndex(x => new { x.ClassId, x.Id }, "IX_waitlist_entries_class_queue")
            .HasFilter("status = 'waiting'");

        // решение: «не больше одной записи в очереди на занятие» закреплено частичным уникальным
        // индексом, чтобы правило держалось и при гонке запросов, а не только проверкой в коде.
        builder
            .HasIndex(x => new { x.UserId, x.ClassId }, "UX_waitlist_entries_user_class_waiting")
            .IsUnique()
            .HasFilter("status = 'waiting'");

        // решение: у внешних ключей user_id и class_id есть полные индексы: частичные индексы по
        // status = 'waiting' не помогают каскадному удалению, и оно просматривало бы таблицу целиком.
        builder.HasIndex(x => x.UserId, "IX_waitlist_entries_user_id").IsCreatedConcurrently();

        builder.HasIndex(x => x.ClassId, "IX_waitlist_entries_class_id").IsCreatedConcurrently();
    }
}
