using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DataAccessLayer.Configurations;

public class EnrollmentConfiguration : IEntityTypeConfiguration<Enrollment>
{
    public void Configure(EntityTypeBuilder<Enrollment> builder)
    {
        builder.ToTable("enrollments", table =>
        {
            table.HasCheckConstraint("CK_enrollments_seats_positive", "seats > 0");
            table.HasCheckConstraint("CK_enrollments_status", "status IN ('active', 'cancelled')");
            // решение: refunded_visits задан ровно у отменённых броней. Иначе отменённая бронь без
            // значения молча отдала бы refundedVisits = 0, а у активной оно не имеет смысла.
            table.HasCheckConstraint(
                "CK_enrollments_refunded_visits",
                "(status = 'active' AND refunded_visits IS NULL) OR (status = 'cancelled' AND refunded_visits IS NOT NULL AND refunded_visits BETWEEN 0 AND seats)");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.UserId).HasColumnName("user_id");
        builder.Property(x => x.ClassId).HasColumnName("class_id");
        builder.Property(x => x.Seats).HasColumnName("seats");
        builder.Property(x => x.Status).HasColumnName("status").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.CancelledAt).HasColumnName("cancelled_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.RefundedVisits).HasColumnName("refunded_visits");

        builder.HasIndex(x => x.ClassId).HasDatabaseName("IX_enrollments_class_id");

        builder
            .HasIndex(x => x.ClassId, "IX_enrollments_class_id_active")
            .HasFilter("status = 'active'")
            .IncludeProperties(x => new { x.Seats, x.UserId });

        builder
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.UserId);

        builder
            .HasOne(x => x.Class)
            .WithMany(x => x.Enrollments)
            .HasForeignKey(x => x.ClassId);
    }
}
