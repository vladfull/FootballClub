using FootballClub.BuildingBlocks.Messaging;
using FootballClub.BuildingBlocks.Persistence;
using FootballClub.Ticketing.Sales;
using FootballClub.Ticketing.Venue;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Ticketing;

/// <summary>Контекст бази <c>ticketing</c>: стадіон, події продажу, службові outbox/inbox.</summary>
/// <param name="options">Параметри контексту.</param>
public sealed class TicketingDb(DbContextOptions<TicketingDb> options) : DbContext(options)
{
    /// <summary>Стадіони.</summary>
    public DbSet<Stadium> Stadiums => Set<Stadium>();
    /// <summary>Сектори.</summary>
    public DbSet<Sector> Sectors => Set<Sector>();
    /// <summary>Місця.</summary>
    public DbSet<Seat> Seats => Set<Seat>();
    /// <summary>Події продажу.</summary>
    public DbSet<SaleEvent> SaleEvents => Set<SaleEvent>();
    /// <summary>Сектори події продажу.</summary>
    public DbSet<SaleSector> SaleSectors => Set<SaleSector>();
    /// <summary>Цінові категорії.</summary>
    public DbSet<PriceCategory> PriceCategories => Set<PriceCategory>();
    /// <summary>Вболівальники.</summary>
    public DbSet<Fan> Fans => Set<Fan>();
    /// <summary>Членства.</summary>
    public DbSet<Loyalty.Membership> Memberships => Set<Loyalty.Membership>();
    /// <summary>Журнал балів лояльності.</summary>
    public DbSet<Loyalty.LoyaltyEntry> LoyaltyLedger => Set<Loyalty.LoyaltyEntry>();
    /// <summary>Замовлення.</summary>
    public DbSet<Order> Orders => Set<Order>();
    /// <summary>Рядки замовлень.</summary>
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    /// <summary>Квитки.</summary>
    public DbSet<Ticket> Tickets => Set<Ticket>();
    /// <summary>Повернення коштів.</summary>
    public DbSet<Refund> Refunds => Set<Refund>();
    /// <summary>Продукти абонементів.</summary>
    public DbSet<SeasonTicketProduct> SeasonProducts => Set<SeasonTicketProduct>();
    /// <summary>Абонементи.</summary>
    public DbSet<SeasonTicket> SeasonTickets => Set<SeasonTicket>();
    /// <summary>Журнал сканувань на вході.</summary>
    public DbSet<EntryScan> EntryScans => Set<EntryScan>();
    /// <summary>Налаштування.</summary>
    public DbSet<Setting> Settings => Set<Setting>();
    /// <summary>Ціни секторів.</summary>
    public DbSet<SeatPrice> SeatPrices => Set<SeatPrice>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.ApplyMessaging("messaging", inbox: true);
        b.Entity<Stadium>(e => { e.ToTable("stadiums"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever(); e.Property(x => x.Name).HasMaxLength(200); e.Property(x => x.City).HasMaxLength(100); });
        b.Entity<Sector>(e =>
        {
            e.ToTable("sectors"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Code).HasMaxLength(20); e.Property(x => x.Name).HasMaxLength(100);
            e.HasIndex(x => new { x.StadiumId, x.Code }).IsUnique();
            e.HasOne<Stadium>().WithMany().HasForeignKey(x => x.StadiumId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Seat>(e =>
        {
            e.ToTable("seats"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever();
            e.HasIndex(x => new { x.SectorId, x.Row, x.Number }).IsUnique();
            e.HasOne<Sector>().WithMany().HasForeignKey(x => x.SectorId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<SaleEvent>(e =>
        {
            e.ToTable("sale_events"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever();
            e.Ignore(x => x.IsEditable);
            e.Property(x => x.Version).HasColumnName("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Competition).HasMaxLength(200); e.Property(x => x.Opponent).HasMaxLength(200);
            e.HasIndex(x => x.MatchId).IsUnique(); e.HasIndex(x => x.Status);
            e.HasOne<Stadium>().WithMany().HasForeignKey(x => x.StadiumId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<SaleSector>(e =>
        {
            e.ToTable("sale_sectors"); e.HasKey(x => new { x.SaleEventId, x.SectorId });
            e.HasOne<SaleEvent>().WithMany().HasForeignKey(x => x.SaleEventId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Sector>().WithMany().HasForeignKey(x => x.SectorId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<PriceCategory>(e =>
        {
            e.ToTable("price_categories"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Name).HasMaxLength(100); e.Property(x => x.Price).HasPrecision(12, 2);
            e.HasOne<SaleEvent>().WithMany().HasForeignKey(x => x.SaleEventId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<SeatPrice>(e =>
        {
            e.ToTable("seat_prices"); e.HasKey(x => new { x.SaleEventId, x.SectorId });
            e.HasOne<SaleEvent>().WithMany().HasForeignKey(x => x.SaleEventId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Sector>().WithMany().HasForeignKey(x => x.SectorId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PriceCategory>().WithMany().HasForeignKey(x => x.PriceCategoryId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<Setting>(e => { e.ToTable("settings"); e.HasKey(x => x.Key); e.Property(x => x.Key).HasMaxLength(60); });
        b.Entity<Loyalty.Membership>(e => { e.ToTable("memberships"); e.HasKey(x => x.FanId); e.Property(x => x.FanId).ValueGeneratedNever(); });
        b.Entity<Loyalty.LoyaltyEntry>(e =>
        {
            e.ToTable("loyalty_ledger"); e.HasKey(x => x.Id); e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20); e.Property(x => x.Note).HasMaxLength(300);
            e.HasIndex(x => x.FanId);
            e.HasIndex(x => new { x.Kind, x.RefId }).IsUnique().HasFilter("ref_id IS NOT NULL").HasDatabaseName("ux_loyalty_kind_ref");
        });
        b.Entity<Fan>(e => { e.ToTable("fans"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever(); e.Property(x => x.Email).HasMaxLength(256); e.Property(x => x.DisplayName).HasMaxLength(200); e.Property(x => x.Language).HasMaxLength(5); e.Property(x => x.Phone).HasMaxLength(30); });
        b.Entity<Order>(e =>
        {
            e.ToTable("orders"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100); e.Property(x => x.Currency).HasMaxLength(3); e.Property(x => x.Provider).HasMaxLength(30);
            e.Property(x => x.PaymentRef).HasMaxLength(100); e.Property(x => x.PaymentUrl).HasMaxLength(500); e.Property(x => x.TotalAmount).HasPrecision(12, 2);
            e.HasIndex(x => x.IdempotencyKey).IsUnique();
            e.HasIndex(x => x.HoldId).IsUnique().HasFilter("hold_id IS NOT NULL");
            e.HasIndex(x => x.PaymentRef);
            e.HasIndex(x => x.FanId);
            e.HasIndex(x => x.ExpiresAt).HasFilter("status = 'PendingPayment'");
            e.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<SaleEvent>().WithMany().HasForeignKey(x => x.SaleEventId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SeasonTicketProduct>().WithMany().HasForeignKey(x => x.SeasonTicketProductId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<OrderItem>(e =>
        {
            e.ToTable("order_items"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever(); e.Property(x => x.Price).HasPrecision(12, 2);
            e.HasOne<Seat>().WithMany().HasForeignKey(x => x.SeatId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Ticket>(e =>
        {
            e.ToTable("tickets"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20); e.Property(x => x.QrToken).HasMaxLength(64); e.Property(x => x.Price).HasPrecision(12, 2);
            e.HasIndex(x => x.QrToken).IsUnique();
            e.HasIndex(x => new { x.SaleEventId, x.SeatId }).IsUnique().HasFilter("status IN ('Active','Used','PendingDecision')").HasDatabaseName("ux_tickets_event_seat_live");
            e.HasIndex(x => x.FanId); e.HasIndex(x => x.OrderId);
            e.HasOne<SaleEvent>().WithMany().HasForeignKey(x => x.SaleEventId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Seat>().WithMany().HasForeignKey(x => x.SeatId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Refund>(e =>
        {
            e.ToTable("refunds"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Amount).HasPrecision(12, 2); e.Property(x => x.Reason).HasMaxLength(30); e.Property(x => x.Status).HasMaxLength(20); e.Property(x => x.ProviderRef).HasMaxLength(100);
            e.HasIndex(x => x.OrderId); e.HasIndex(x => x.Status);
        });
        b.Entity<SeasonTicketProduct>(e =>
        {
            e.ToTable("season_ticket_products"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Season).HasMaxLength(20); e.Property(x => x.Name).HasMaxLength(200); e.Property(x => x.Price).HasPrecision(12, 2);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
        });
        b.Entity<SeasonTicket>(e =>
        {
            e.ToTable("season_tickets"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => x.FanId); e.HasIndex(x => x.OrderId); e.HasIndex(x => new { x.SeatId, x.Status });
            e.HasOne<SeasonTicketProduct>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Seat>().WithMany().HasForeignKey(x => x.SeatId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<EntryScan>(e =>
        {
            e.ToTable("entry_scans"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Gate).HasMaxLength(50); e.Property(x => x.Reason).HasMaxLength(30); e.Property(x => x.Result).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => new { x.SaleEventId, x.Result }); e.HasIndex(x => x.TicketId);
        });
        b.UseSnakeCaseColumns(typeof(OutboxMessage), typeof(InboxMessage));
    }
}

/// <summary>Маркер збірки Ticketing для архітектурних тестів.</summary>
public sealed class AssemblyMarker;
