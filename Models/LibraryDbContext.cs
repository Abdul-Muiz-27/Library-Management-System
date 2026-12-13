using System;
using System.Collections.Generic;
using Library_Management_System.Models.Library;
using Microsoft.EntityFrameworkCore;

namespace Library_Management_System.Models;

public partial class LibraryDbContext : DbContext
{
    public LibraryDbContext(DbContextOptions<LibraryDbContext> options)
        : base(options)
    {
    }

    public virtual DbSet<AuditLog> AuditLogs { get; set; }

    public virtual DbSet<Book> Books { get; set; }

    public virtual DbSet<BookCopy> BookCopies { get; set; }

    public virtual DbSet<Borrowing> Borrowings { get; set; }

    public virtual DbSet<Fine> Fines { get; set; }

    public virtual DbSet<FineCharge> FineCharges { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.ToTable("AuditLog");

            entity.HasIndex(e => new { e.ActorUserId, e.OccurredAtUtc }, "IX_AuditLog_Actor_OccurredAt");

            entity.HasIndex(e => new { e.EntityName, e.AffectedRecordId, e.OccurredAtUtc }, "IX_AuditLog_Entity_Record_OccurredAt");

            entity.Property(e => e.ActionType).HasMaxLength(50);
            entity.Property(e => e.ActorUserId).HasMaxLength(450);
            entity.Property(e => e.ActorNameSnapshot).HasMaxLength(256);
            entity.Property(e => e.AffectedRecordId).HasMaxLength(100);
            entity.Property(e => e.EntityName).HasMaxLength(128);
            entity.Property(e => e.OccurredAtUtc).HasDefaultValueSql("(sysutcdatetime())", "DF_AuditLog_OccurredAtUtc");
        });

        modelBuilder.Entity<Book>(entity =>
        {
            entity.ToTable("Book");

            entity.HasIndex(e => e.Title, "IX_Book_Title");

            entity.HasIndex(e => e.ISBN, "UQ_Book_ISBN").IsUnique();

            entity.Property(e => e.AuthorNames).HasMaxLength(1000);
            entity.Property(e => e.Category).HasMaxLength(100);
            entity.Property(e => e.CurrentPrice).HasColumnType("decimal(28, 2)");
            entity.Property(e => e.Description).HasMaxLength(2000);
            entity.Property(e => e.Edition).HasMaxLength(50);
            entity.Property(e => e.ISBN).HasMaxLength(20);
            entity.Property(e => e.IsActive).HasDefaultValue(true, "DF_Book_IsActive");
            entity.Property(e => e.Language).HasMaxLength(50);
            entity.Property(e => e.Publisher).HasMaxLength(200);
            entity.Property(e => e.Subtitle).HasMaxLength(300);
            entity.Property(e => e.Title).HasMaxLength(300);
        });

        modelBuilder.Entity<BookCopy>(entity =>
        {
            entity.ToTable("BookCopy");

            entity.HasIndex(e => new { e.BookId, e.Status }, "IX_BookCopy_Book_Status");

            entity.HasIndex(e => e.AccessionNumber, "UQ_BookCopy_AccessionNumber").IsUnique();

            entity.Property(e => e.AccessionNumber).HasMaxLength(50);
            entity.Property(e => e.CreatedAtUtc).HasDefaultValueSql("(sysutcdatetime())", "DF_BookCopy_CreatedAtUtc");
            entity.Property(e => e.RowVersion)
                .IsRowVersion()
                .IsConcurrencyToken();
            entity.Property(e => e.Status)
                .HasMaxLength(10)
                .HasDefaultValue("Available", "DF_BookCopy_Status");

            entity.HasOne(d => d.Book).WithMany(p => p.BookCopies)
                .HasForeignKey(d => d.BookId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_BookCopy_Book");
        });

        modelBuilder.Entity<Borrowing>(entity =>
        {
            entity.ToTable("Borrowing");

            entity.HasIndex(e => e.BorrowerUserId, "IX_Borrowing_Active_Borrower").HasFilter("([Status]=N'Active')");

            entity.HasIndex(e => e.DueAtUtc, "IX_Borrowing_Active_DueAt").HasFilter("([Status]=N'Active')");

            entity.HasIndex(e => new { e.BorrowerUserId, e.IssuedAtUtc }, "IX_Borrowing_Borrower_IssuedAt");

            entity.HasIndex(e => e.BookCopyId, "UX_Borrowing_OneActivePerCopy")
                .IsUnique()
                .HasFilter("([Status]=N'Active')");

            entity.Property(e => e.BookPriceSnapshot).HasColumnType("decimal(28, 2)");
            entity.Property(e => e.FineRateSnapshot)
                .HasDefaultValue(0.00050000m, "DF_Borrowing_FineRateSnapshot")
                .HasColumnType("decimal(9, 8)");
            entity.Property(e => e.BorrowerUserId).HasMaxLength(450);
            entity.Property(e => e.IssuedByUserId).HasMaxLength(450);
            entity.Property(e => e.ReceivedByUserId).HasMaxLength(450);
            entity.Property(e => e.RowVersion)
                .IsRowVersion()
                .IsConcurrencyToken();
            entity.Property(e => e.Status).HasMaxLength(10);

            entity.HasOne(d => d.BookCopy).WithMany(p => p.Borrowings)
                .HasForeignKey(d => d.BookCopyId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Borrowing_BookCopy");
        });

        modelBuilder.Entity<Fine>(entity =>
        {
            entity.ToTable("Fine");

            entity.HasIndex(e => new { e.BorrowerUserId, e.Status }, "IX_Fine_Borrower_Status");

            entity.HasIndex(e => new { e.BorrowerUserId, e.BookCopyId }, "UQ_Fine_Borrower_BookCopy").IsUnique();

            entity.Property(e => e.CreatedAtUtc).HasDefaultValueSql("(sysutcdatetime())", "DF_Fine_CreatedAtUtc");
            entity.Property(e => e.OutstandingAmount).HasColumnType("decimal(28, 2)");
            entity.Property(e => e.BorrowerUserId).HasMaxLength(450);
            entity.Property(e => e.Status).HasMaxLength(10);
            entity.Property(e => e.UpdatedAtUtc).HasDefaultValueSql("(sysutcdatetime())", "DF_Fine_UpdatedAtUtc");

            entity.HasOne(d => d.BookCopy).WithMany(p => p.Fines)
                .HasForeignKey(d => d.BookCopyId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Fine_BookCopy");
        });

        modelBuilder.Entity<FineCharge>(entity =>
        {
            entity.ToTable("FineCharge");

            entity.HasIndex(e => new { e.FineId, e.CalculatedAtUtc }, "IX_FineCharge_Fine_CalculatedAt");

            entity.HasIndex(e => e.BorrowingId, "UQ_FineCharge_Borrowing").IsUnique();

            entity.Property(e => e.BookPriceSnapshot).HasColumnType("decimal(28, 2)");
            entity.Property(e => e.ChargeAmount).HasColumnType("decimal(28, 2)");
            entity.Property(e => e.FineRateSnapshot).HasColumnType("decimal(9, 8)");

            entity.HasOne(d => d.Borrowing).WithOne(p => p.FineCharge)
                .HasForeignKey<FineCharge>(d => d.BorrowingId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_FineCharge_Borrowing");

            entity.HasOne(d => d.Fine).WithMany(p => p.FineCharges)
                .HasForeignKey(d => d.FineId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_FineCharge_Fine");
        });

        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}
