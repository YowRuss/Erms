using Erms.Models.Constants;
using Erms.Models.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erms.Data;

/// <summary>
/// EF Core context for MySQL 8 (utf8mb4). Table and column names are the PascalCase DbSet and
/// property names, which matters because MySQL on Linux is case-sensitive.
/// </summary>
public class ErmsDbContext(
    DbContextOptions<ErmsDbContext> options,
    IDataChangeNotifier changeNotifier,
    TimeProvider timeProvider) : DbContext(options)
{
    private readonly DataChangeSet _pendingChanges = new();

    // Core
    public DbSet<User> Users => Set<User>();
    public DbSet<Position> Positions => Set<Position>();
    public DbSet<LearningArea> LearningAreas => Set<LearningArea>();

    // Personal Data Sheet
    public DbSet<PdsPersonalInfo> PdsPersonalInfo => Set<PdsPersonalInfo>();
    public DbSet<PdsSpouse> PdsSpouses => Set<PdsSpouse>();
    public DbSet<PdsFather> PdsFathers => Set<PdsFather>();
    public DbSet<PdsMother> PdsMothers => Set<PdsMother>();
    public DbSet<PdsChild> PdsChildren => Set<PdsChild>();
    public DbSet<PdsEducation> PdsEducation => Set<PdsEducation>();
    public DbSet<PdsEligibility> PdsEligibility => Set<PdsEligibility>();
    public DbSet<PdsWorkExperience> PdsWorkExperience => Set<PdsWorkExperience>();
    public DbSet<PdsVoluntaryWork> PdsVoluntaryWork => Set<PdsVoluntaryWork>();
    public DbSet<PdsLearningDevelopment> PdsLearningDevelopment => Set<PdsLearningDevelopment>();
    public DbSet<PdsOtherInformation> PdsOtherInformation => Set<PdsOtherInformation>();
    public DbSet<PdsQuestionnaire> PdsQuestionnaire => Set<PdsQuestionnaire>();
    public DbSet<PdsReference> PdsReferences => Set<PdsReference>();
    public DbSet<PdsPage4Details> PdsPage4Details => Set<PdsPage4Details>();

    // SALN
    public DbSet<SalnInfo> SalnInfo => Set<SalnInfo>();
    public DbSet<SalnUnmarriedChild> SalnUnmarriedChildren => Set<SalnUnmarriedChild>();
    public DbSet<SalnRealProperty> SalnRealProperties => Set<SalnRealProperty>();
    public DbSet<SalnPersonalProperty> SalnPersonalProperties => Set<SalnPersonalProperty>();
    public DbSet<SalnLiability> SalnLiabilities => Set<SalnLiability>();
    public DbSet<SalnBusinessInterest> SalnBusinessInterests => Set<SalnBusinessInterest>();
    public DbSet<SalnRelativeGov> SalnRelativesGov => Set<SalnRelativeGov>();

    // Service & Leave
    public DbSet<ServiceRecord> ServiceRecords => Set<ServiceRecord>();
    public DbSet<ServiceRecordTemplate> ServiceRecordTemplate => Set<ServiceRecordTemplate>();
    public DbSet<OfficialFormTemplate> OfficialFormTemplates => Set<OfficialFormTemplate>();
    public DbSet<SalaryMatrix> SalaryMatrices => Set<SalaryMatrix>();
    public DbSet<SalaryMatrixCell> SalaryMatrixCells => Set<SalaryMatrixCell>();
    public DbSet<EmployeeStepHistory> EmployeeStepHistory => Set<EmployeeStepHistory>();
    public DbSet<SalarySetting> SalarySettings => Set<SalarySetting>();
    public DbSet<LeaveApplication> LeaveApplications => Set<LeaveApplication>();
    public DbSet<LeaveCreditBalance> LeaveCreditBalances => Set<LeaveCreditBalance>();
    public DbSet<LeaveCreditLog> LeaveCreditLogs => Set<LeaveCreditLog>();
    public DbSet<LeaveCreditSetting> LeaveCreditSettings => Set<LeaveCreditSetting>();
    public DbSet<CtoApplication> CtoApplications => Set<CtoApplication>();
    public DbSet<CtoCreditLedger> CtoCreditLedger => Set<CtoCreditLedger>();
    public DbSet<Seminar> Seminars => Set<Seminar>();
    public DbSet<ServiceCredit> ServiceCredits => Set<ServiceCredit>();

    // Communications
    public DbSet<AnnouncementType> AnnouncementTypes => Set<AnnouncementType>();
    public DbSet<Announcement> Announcements => Set<Announcement>();
    public DbSet<AnnouncementAcknowledgment> AnnouncementAcknowledgments => Set<AnnouncementAcknowledgment>();
    public DbSet<EventType> EventTypes => Set<EventType>();
    public DbSet<Event> Events => Set<Event>();
    public DbSet<EventAttendee> EventAttendees => Set<EventAttendee>();
    public DbSet<HrMessage> HrMessages => Set<HrMessage>();

    // References
    public DbSet<Holiday> Holidays => Set<Holiday>();
    public DbSet<RefRegion> RefRegions => Set<RefRegion>();
    public DbSet<RefProvince> RefProvinces => Set<RefProvince>();
    public DbSet<RefCity> RefCities => Set<RefCity>();
    public DbSet<RefBarangay> RefBarangays => Set<RefBarangay>();
    public DbSet<School> Schools => Set<School>();
    public DbSet<Country> Countries => Set<Country>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Money and generic decimals; leave-credit columns override this with (10,3).
        configurationBuilder.Properties<decimal>().HavePrecision(15, 2);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasCharSet("utf8mb4");
        // Case-insensitive but accent-sensitive, so "PEÑA" and "PENA" remain distinct.
        modelBuilder.UseCollation("utf8mb4_0900_as_ci");

        // Table name = DbSet property name (PascalCase), set explicitly for clarity.
        foreach (var property in GetType().GetProperties()
                     .Where(p => p.PropertyType.IsGenericType && p.PropertyType.GetGenericTypeDefinition() == typeof(DbSet<>)))
        {
            modelBuilder.Entity(property.PropertyType.GetGenericArguments()[0]).ToTable(property.Name);
        }

        ConfigureCore(modelBuilder);
        ConfigurePds(modelBuilder);
        ConfigureSaln(modelBuilder);
        ConfigureServiceAndLeave(modelBuilder);
        ConfigureCommunications(modelBuilder);
        ConfigureReferences(modelBuilder);
    }

    private static void ConfigureCore(ModelBuilder mb)
    {
        mb.Entity<User>(e =>
        {
            e.HasIndex(u => u.Username).IsUnique();
            e.HasIndex(u => u.Email).IsUnique();
            e.HasIndex(u => new { u.Status, u.EmployeeType });

            e.Property(u => u.Status).HasDefaultValue(UserStatuses.Active);
            // DB default true; sentinel true means "false" is still written explicitly on insert.
            e.Property(u => u.MustChangePassword).HasDefaultValue(true).HasSentinel(true);
            e.Property(u => u.ProfileImage).HasColumnType("longblob");

            e.HasOne(u => u.Position).WithMany().HasForeignKey(u => u.PositionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(u => u.LearningArea).WithMany().HasForeignKey(u => u.LearningAreaId).OnDelete(DeleteBehavior.Restrict);

            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Users_RoleId", "`RoleId` IN (1, 2, 3)");
                t.HasCheckConstraint("CK_Users_EmployeeType", "`EmployeeType` IN (0, 1)");
                t.HasCheckConstraint("CK_Users_StepIncrement", "`StepIncrement` BETWEEN 1 AND 8");
                t.HasCheckConstraint("CK_Users_Status", "`Status` IN ('Active', 'Inactive')");
            });
        });

        mb.Entity<Position>(e =>
        {
            e.HasIndex(p => p.PositionName).IsUnique();
            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Positions_SalaryGrade", "`SalaryGrade` BETWEEN 1 AND 33");
                t.HasCheckConstraint("CK_Positions_Category", "`Category` IN ('Teaching', 'Non-Teaching')");
            });
        });

        mb.Entity<LearningArea>().HasIndex(l => l.Name).IsUnique();
    }

    private static void ConfigurePds(ModelBuilder mb)
    {
        mb.Entity<PdsPersonalInfo>(e =>
        {
            e.HasOne(p => p.User).WithOne(u => u.PdsPersonalInfo)
                .HasForeignKey<PdsPersonalInfo>(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(p => p.Country).WithMany().HasForeignKey(p => p.CountryId).OnDelete(DeleteBehavior.SetNull);
            e.Property(p => p.Height).HasPrecision(5, 2);
            e.Property(p => p.Weight).HasPrecision(6, 2);
            e.HasIndex(p => p.Status);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_PdsPersonalInfo_Sex", "`Sex` IN (0, 1)");
                t.HasCheckConstraint("CK_PdsPersonalInfo_Citizenship", "`Citizenship` IN (1, 2)");
            });
        });

        OwnedByUser<PdsSpouse>(mb, unique: true);
        OwnedByUser<PdsFather>(mb, unique: true);
        OwnedByUser<PdsMother>(mb, unique: true);
        OwnedByUser<PdsChild>(mb);
        OwnedByUser<PdsEducation>(mb);
        OwnedByUser<PdsEligibility>(mb);
        OwnedByUser<PdsWorkExperience>(mb);
        OwnedByUser<PdsVoluntaryWork>(mb);
        OwnedByUser<PdsLearningDevelopment>(mb);
        OwnedByUser<PdsOtherInformation>(mb);
        OwnedByUser<PdsQuestionnaire>(mb, unique: true);
        OwnedByUser<PdsReference>(mb);
        OwnedByUser<PdsPage4Details>(mb, unique: true);

        mb.Entity<PdsEducation>()
            .HasOne(p => p.School).WithMany().HasForeignKey(p => p.SchoolId).OnDelete(DeleteBehavior.SetNull);

        mb.Entity<PdsLearningDevelopment>(e =>
        {
            e.Property(p => p.ProofOfCompletion).HasColumnType("longblob");
            e.Property(p => p.ProofOfInvitation).HasColumnType("longblob");
        });

        mb.Entity<PdsPage4Details>(e =>
        {
            e.Property(p => p.PassportPhoto).HasColumnType("longblob");
            e.Property(p => p.RightThumbmark).HasColumnType("longblob");
            e.Property(p => p.ESignature).HasColumnType("longblob");
        });
    }

    private static void ConfigureSaln(ModelBuilder mb)
    {
        mb.Entity<SalnInfo>(e =>
        {
            e.HasOne(s => s.User).WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(s => new { s.UserId, s.AsOfDate }).IsUnique();
            e.HasMany(s => s.UnmarriedChildren).WithOne(c => c.SalnInfo).HasForeignKey(c => c.SalnInfoId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(s => s.RealProperties).WithOne(c => c.SalnInfo).HasForeignKey(c => c.SalnInfoId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(s => s.PersonalProperties).WithOne(c => c.SalnInfo).HasForeignKey(c => c.SalnInfoId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(s => s.Liabilities).WithOne(c => c.SalnInfo).HasForeignKey(c => c.SalnInfoId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(s => s.BusinessInterests).WithOne(c => c.SalnInfo).HasForeignKey(c => c.SalnInfoId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(s => s.RelativesGov).WithOne(c => c.SalnInfo).HasForeignKey(c => c.SalnInfoId).OnDelete(DeleteBehavior.Cascade);
        });

        mb.Entity<SalnUnmarriedChild>().ToTable(t =>
            t.HasCheckConstraint("CK_SalnUnmarriedChildren_Age", "`Age` BETWEEN 0 AND 17"));
    }

    private static void ConfigureServiceAndLeave(ModelBuilder mb)
    {
        mb.Entity<ServiceRecord>(e =>
        {
            e.HasOne(s => s.User).WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
            // Retiring a position must not delete service history; the snapshotted Designation carries on.
            e.HasOne(s => s.Position).WithMany().HasForeignKey(s => s.PositionId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(s => new { s.UserId, s.DateFrom });
        });

        mb.Entity<ServiceRecordTemplate>(e =>
        {
            e.HasOne<User>().WithMany().HasForeignKey(t => t.UpdatedById).OnDelete(DeleteBehavior.SetNull);
            e.Property(t => t.Id).ValueGeneratedNever();
            e.ToTable(t => t.HasCheckConstraint("CK_ServiceRecordTemplate_Single", "`Id` = 1"));
        });

        mb.Entity<SalaryMatrix>(e =>
        {
            e.HasOne<User>().WithMany().HasForeignKey(m => m.CreatedById).OnDelete(DeleteBehavior.SetNull);
            // One schedule per start date, so "the matrix in force on D" is never ambiguous.
            e.HasIndex(m => m.EffectiveFrom).IsUnique();
        });

        mb.Entity<SalaryMatrixCell>(e =>
        {
            e.HasOne(c => c.SalaryMatrix).WithMany(m => m.Cells)
                .HasForeignKey(c => c.SalaryMatrixId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(c => new { c.SalaryMatrixId, c.SalaryGrade, c.Step }).IsUnique();
            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_SalaryMatrixCells_SalaryGrade", "`SalaryGrade` BETWEEN 1 AND 33");
                t.HasCheckConstraint("CK_SalaryMatrixCells_Step", "`Step` BETWEEN 1 AND 8");
                t.HasCheckConstraint("CK_SalaryMatrixCells_Amount", "`Amount` > 0");
            });
        });

        mb.Entity<EmployeeStepHistory>(e =>
        {
            e.HasOne(h => h.User).WithMany().HasForeignKey(h => h.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(h => h.Position).WithMany().HasForeignKey(h => h.PositionId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<User>().WithMany().HasForeignKey(h => h.GrantedById).OnDelete(DeleteBehavior.SetNull);
            // One step change per employee per day: two rows on one date have no defined order.
            e.HasIndex(h => new { h.UserId, h.EffectiveFrom }).IsUnique();
            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_EmployeeStepHistory_Step", "`Step` BETWEEN 1 AND 8");
                t.HasCheckConstraint("CK_EmployeeStepHistory_Reason",
                    "`Reason` IN ('INITIAL', 'LENGTH', 'MERIT', 'PROMOTION', 'CORRECTION')");
            });
        });

        mb.Entity<SalarySetting>(e => e.ToTable(t =>
        {
            t.HasCheckConstraint("CK_SalarySettings_StepIntervalMonths", "`StepIntervalMonths` BETWEEN 1 AND 120");
            t.HasCheckConstraint("CK_SalarySettings_MaxStep", "`MaxStep` BETWEEN 1 AND 8");
        }));

        mb.Entity<OfficialFormTemplate>(e =>
        {
            e.HasOne<User>().WithMany().HasForeignKey(t => t.UpdatedById).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(t => t.FormKey).IsUnique();
            e.ToTable(t => t.HasCheckConstraint(
                "CK_OfficialFormTemplates_FormKey", "`FormKey` IN ('LEAVE', 'CTO')"));
        });

        mb.Entity<LeaveApplication>(e =>
        {
            e.HasOne(l => l.User).WithMany().HasForeignKey(l => l.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(l => l.ReviewedById).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(l => new { l.UserId, l.Status });
            e.HasIndex(l => new { l.Status, l.DateFrom });
            e.Property(l => l.Attachment).HasColumnType("longblob");
            e.Property(l => l.WorkingDays).HasPrecision(6, 2);
            e.Property(l => l.DaysWithPay).HasPrecision(6, 2);
            e.Property(l => l.DaysWithoutPay).HasPrecision(6, 2);
            e.Property(l => l.ServiceCreditsUsed).HasPrecision(10, 3);
            e.Property(l => l.SeminarCreditsUsed).HasPrecision(10, 3);
            e.Property(l => l.ScDeduction).HasPrecision(10, 3);
            e.Property(l => l.CreditsDeducted).HasPrecision(10, 3);
            e.ToTable(t => t.HasCheckConstraint(
                "CK_LeaveApplications_Status", "`Status` IN ('PENDING', 'APPROVED', 'DISAPPROVED')"));
        });

        mb.Entity<LeaveCreditBalance>(e =>
        {
            e.HasOne(b => b.User).WithOne(u => u.LeaveCreditBalance)
                .HasForeignKey<LeaveCreditBalance>(b => b.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(b => b.VlBalance).HasPrecision(10, 3);
            e.Property(b => b.SlBalance).HasPrecision(10, 3);
            e.Property(b => b.ServiceCredits).HasPrecision(10, 3);
            e.Property(b => b.SeminarCredits).HasPrecision(10, 3);
            e.Property(b => b.LastUpdatedAt).IsConcurrencyToken();
        });

        mb.Entity<LeaveCreditLog>(e =>
        {
            e.HasOne(l => l.User).WithMany().HasForeignKey(l => l.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(l => l.CreatedById).OnDelete(DeleteBehavior.SetNull);
            e.Property(l => l.Amount).HasPrecision(10, 3);
            e.Property(l => l.BalanceAfter).HasPrecision(10, 3);
            e.HasIndex(l => new { l.UserId, l.CreatedAt });
            e.HasIndex(l => new { l.ReferenceType, l.ReferenceId });
        });

        mb.Entity<CtoApplication>(e =>
        {
            e.HasOne(c => c.User).WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(c => c.ReviewedById).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(c => new { c.UserId, c.Status });
            e.HasIndex(c => new { c.Status, c.DateFrom });
            e.Property(c => c.HoursUsed).HasPrecision(8, 2);
            e.Property(c => c.DaysApplied).HasPrecision(6, 2);
            e.Property(c => c.BalanceBefore).HasPrecision(10, 2);
            e.Property(c => c.BalanceAfter).HasPrecision(10, 2);
            e.ToTable(t => t.HasCheckConstraint(
                "CK_CtoApplications_Status", "`Status` IN ('PENDING', 'APPROVED', 'DISAPPROVED')"));
        });

        mb.Entity<CtoCreditLedger>(e =>
        {
            e.HasOne(l => l.User).WithMany().HasForeignKey(l => l.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(l => l.CreatedById).OnDelete(DeleteBehavior.SetNull);
            e.Property(l => l.Hours).HasPrecision(8, 2);
            e.Property(l => l.BalanceAfter).HasPrecision(10, 2);
            e.HasIndex(l => new { l.UserId, l.OvertimeDate });
            e.HasIndex(l => new { l.ReferenceType, l.ReferenceId });
        });

        mb.Entity<LeaveCreditSetting>(e =>
        {
            e.Property(s => s.Id).ValueGeneratedNever();
            e.Property(s => s.MonthlyVlAccrual).HasPrecision(6, 3);
            e.Property(s => s.MonthlySlAccrual).HasPrecision(6, 3);
            e.Property(s => s.SeminarHourRate).HasPrecision(6, 3);
            e.HasData(SeedData.LeaveCreditSettings);
        });

        mb.Entity<Seminar>(e =>
        {
            e.HasOne(s => s.User).WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(s => s.ReviewedById).OnDelete(DeleteBehavior.SetNull);
            e.Property(s => s.Hours).HasPrecision(6, 2);
            e.Property(s => s.Rate).HasPrecision(6, 3);
            e.Property(s => s.CreditsEarned).HasPrecision(10, 3);
            e.Property(s => s.Attachment).HasColumnType("longblob");
            e.HasIndex(s => new { s.UserId, s.Status });
        });

        mb.Entity<ServiceCredit>(e =>
        {
            e.HasOne(s => s.User).WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(s => s.Seminar).WithMany().HasForeignKey(s => s.SeminarId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<User>().WithMany().HasForeignKey(s => s.CreatedById).OnDelete(DeleteBehavior.SetNull);
            e.Property(s => s.Credits).HasPrecision(10, 3);
        });
    }

    private static void ConfigureCommunications(ModelBuilder mb)
    {
        mb.Entity<AnnouncementType>(e =>
        {
            e.HasIndex(t => t.Name).IsUnique();
            e.HasData(SeedData.AnnouncementTypes);
        });

        mb.Entity<Announcement>(e =>
        {
            e.HasOne(a => a.AnnouncementType).WithMany().HasForeignKey(a => a.AnnouncementTypeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(a => a.Event).WithMany().HasForeignKey(a => a.EventId).OnDelete(DeleteBehavior.SetNull);
            // Authored content outlives its author: SetNull rather than cascade.
            e.HasOne<User>().WithMany().HasForeignKey(a => a.CreatedById).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(a => new { a.IsPinned, a.PublishAt });
        });

        mb.Entity<AnnouncementAcknowledgment>(e =>
        {
            e.HasOne(a => a.Announcement).WithMany().HasForeignKey(a => a.AnnouncementId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(a => a.User).WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(a => new { a.AnnouncementId, a.UserId }).IsUnique();
        });

        mb.Entity<EventType>(e =>
        {
            e.HasIndex(t => t.Name).IsUnique();
            e.HasData(SeedData.EventTypes);
        });

        mb.Entity<Event>(e =>
        {
            e.HasOne(v => v.EventType).WithMany().HasForeignKey(v => v.EventTypeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(v => v.Adviser).WithMany().HasForeignKey(v => v.AdviserId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<User>().WithMany().HasForeignKey(v => v.CreatedById).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(v => v.StartAt);
            e.HasIndex(v => new { v.AdviserId, v.StartAt });
        });

        mb.Entity<EventAttendee>(e =>
        {
            e.HasOne(a => a.Event).WithMany().HasForeignKey(a => a.EventId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(a => a.User).WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(a => new { a.EventId, a.UserId }).IsUnique();
        });

        mb.Entity<HrMessage>(e =>
        {
            e.HasOne(m => m.Employee).WithMany().HasForeignKey(m => m.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(m => m.Sender).WithMany().HasForeignKey(m => m.SenderId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(m => new { m.EmployeeId, m.CreatedAt });
            e.HasIndex(m => new { m.EmployeeId, m.IsRead });
        });
    }

    private static void ConfigureReferences(ModelBuilder mb)
    {
        mb.Entity<Holiday>(e =>
        {
            e.HasIndex(h => new { h.HolidayDate, h.Name }).IsUnique();
            e.ToTable(t => t.HasCheckConstraint(
                "CK_Holidays_HolidayType", "`HolidayType` IN ('Regular Holiday', 'Special Non-Working', 'School Suspension')"));
        });

        mb.Entity<RefRegion>().HasIndex(r => r.Code).IsUnique();

        mb.Entity<RefProvince>(e =>
        {
            e.HasIndex(p => p.Code).IsUnique();
            e.HasOne(p => p.Region).WithMany().HasForeignKey(p => p.RegionId).OnDelete(DeleteBehavior.Restrict);
        });

        mb.Entity<RefCity>(e =>
        {
            e.HasIndex(c => c.Code).IsUnique();
            e.HasOne(c => c.Region).WithMany().HasForeignKey(c => c.RegionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(c => c.Province).WithMany().HasForeignKey(c => c.ProvinceId).OnDelete(DeleteBehavior.Restrict);
        });

        mb.Entity<RefBarangay>(e =>
        {
            e.HasIndex(b => b.Code).IsUnique();
            e.HasOne(b => b.City).WithMany().HasForeignKey(b => b.CityId).OnDelete(DeleteBehavior.Restrict);
        });

        mb.Entity<School>(e =>
        {
            e.Property(s => s.Id).ValueGeneratedNever();
            e.HasIndex(s => s.SchoolName);
        });

        mb.Entity<Country>(e =>
        {
            e.HasIndex(c => c.Name).IsUnique();
            e.HasData(SeedData.Countries);
        });

        mb.Entity<PasswordResetToken>(e =>
        {
            e.HasOne(t => t.User).WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(t => t.TokenHash).IsUnique();
        });
    }

    /// <summary>Required FK to Users with cascade delete (string-based so it works through the interface).</summary>
    private static void OwnedByUser<T>(ModelBuilder mb, bool unique = false) where T : class, IUserOwned
    {
        EntityTypeBuilder<T> entity = mb.Entity<T>();
        entity.HasOne(typeof(User), nameof(IUserOwned.User))
            .WithMany()
            .HasForeignKey(nameof(IUserOwned.UserId))
            .IsRequired()
            .OnDelete(DeleteBehavior.Cascade);

        var index = entity.HasIndex(nameof(IUserOwned.UserId));
        if (unique)
        {
            index.IsUnique();
        }
    }

    // ---------------------------------------------------------------------------------------------
    // SaveChanges pipeline: timestamps, append-only ledger guard, change notifications.
    // ---------------------------------------------------------------------------------------------

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        var changes = PrepareChanges();
        var result = base.SaveChanges(acceptAllChangesOnSuccess);
        QueueOrPublish(changes);
        return result;
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        var changes = PrepareChanges();
        var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        QueueOrPublish(changes);
        return result;
    }

    internal void PublishPendingChanges()
    {
        if (_pendingChanges.IsEmpty)
        {
            return;
        }

        var snapshot = new DataChangeSet();
        snapshot.MergeFrom(_pendingChanges);
        _pendingChanges.Tables.Clear();
        _pendingChanges.UserIds.Clear();
        changeNotifier.Publish(snapshot);
    }

    internal void DiscardPendingChanges()
    {
        _pendingChanges.Tables.Clear();
        _pendingChanges.UserIds.Clear();
    }

    private DataChangeSet PrepareChanges()
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var changes = new DataChangeSet();

        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached)
            {
                continue;
            }

            if (entry.Entity is LeaveCreditLog && entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException(
                    "LeaveCreditLogs is an append-only ledger. Record a reversing entry instead of editing or deleting.");
            }

            if (entry.Entity is CtoCreditLedger && entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException(
                    "CtoCreditLedger is an append-only ledger. Record a reversing entry instead of editing or deleting.");
            }

            if (entry.Entity is IHasTimestamps stamped)
            {
                if (entry.State == EntityState.Added && stamped.CreatedAt == default)
                {
                    stamped.CreatedAt = now;
                }

                if (entry.State is EntityState.Added or EntityState.Modified)
                {
                    stamped.UpdatedAt = now;
                }
            }

            if (entry.Entity is LeaveCreditLog log && log.CreatedAt == default)
            {
                log.CreatedAt = now;
            }

            if (entry.Entity is CtoCreditLedger ledger && ledger.CreatedAt == default)
            {
                ledger.CreatedAt = now;
            }

            if (entry.Entity is User user && entry.State != EntityState.Added)
            {
                changes.UserIds.Add(user.Id);
            }

            var table = entry.Metadata.GetTableName();
            if (table is not null)
            {
                changes.Tables.Add(table);
            }
        }

        return changes;
    }

    private void QueueOrPublish(DataChangeSet changes)
    {
        if (changes.IsEmpty)
        {
            return;
        }

        if (Database.CurrentTransaction is null)
        {
            changeNotifier.Publish(changes);
        }
        else
        {
            _pendingChanges.MergeFrom(changes);
        }
    }
}