using Dishpatch.Data.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Npgsql;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Dishpatch.Data;

/// <summary>
/// Every table of every service, so one "migrate" builds the whole database. What a service can
/// really reach is decided by its database role, not by this class.
/// </summary>
public sealed class DishpatchDbContext(DbContextOptions<DishpatchDbContext> options) : DbContext(options)
{
    internal const string ApiSchema = "dishpatch";
    internal const string KitchenSchema = "kitchen";
    internal const string DispatchSchema = "dispatch";

    public DbSet<Restaurant> Restaurants => Set<Restaurant>();

    public DbSet<Dish> Dishes => Set<Dish>();

    public DbSet<User> Users => Set<User>();

    public DbSet<Order> Orders => Set<Order>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public DbSet<Courier> Couriers => Set<Courier>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<OrderStatus>().HaveConversion<StatusConverter>().HaveMaxLength(20);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(ApiSchema);

        modelBuilder.Entity<Restaurant>(restaurant =>
        {
            restaurant.ToTable("restaurants", table =>
            {
                table.HasCheckConstraint("ck_restaurants_delivery_minutes", "delivery_minutes > 0");
                table.HasCheckConstraint("ck_restaurants_preparation_seconds", "preparation_seconds > 0");
            });
            restaurant.Property(r => r.Name).HasMaxLength(100);
            restaurant.Property(r => r.Cuisine).HasMaxLength(50);
            restaurant.Property(r => r.Description).HasMaxLength(500);
            restaurant.HasMany(r => r.OpeningHours).WithOne().HasForeignKey(h => h.RestaurantId);
            restaurant.HasMany(r => r.Categories).WithOne().HasForeignKey(c => c.RestaurantId);
        });
        modelBuilder.Entity<OpeningHours>(hours =>
        {
            hours.ToTable("opening_hours", table => table.HasCheckConstraint("ck_opening_hours_day", "day BETWEEN 0 AND 6"));
            hours.HasKey(h => new { h.RestaurantId, h.Day });
        });
        modelBuilder.Entity<MenuCategory>(category =>
        {
            category.ToTable("menu_categories");
            category.Property(c => c.Name).HasMaxLength(100);
            category.HasMany(c => c.Dishes).WithOne().HasForeignKey(d => d.CategoryId);
        });
        modelBuilder.Entity<Dish>(dish =>
        {
            dish.ToTable("dishes", table => table.HasCheckConstraint("ck_dishes_price", "price_cents > 0"));
            dish.Property(d => d.Name).HasMaxLength(100);
            dish.Property(d => d.Description).HasMaxLength(500);
        });

        modelBuilder.Entity<User>(user =>
        {
            user.ToTable("users");
            user.Property(u => u.Subject).HasMaxLength(255);
            user.HasIndex(u => u.Subject).IsUnique();
            user.Property(u => u.DisplayName).HasMaxLength(100);
            user.HasOne<Restaurant>().WithMany().HasForeignKey(u => u.RestaurantId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Order>(order =>
        {
            order.ToTable("orders", table =>
            {
                table.HasCheckConstraint("ck_orders_status", StatusConverter.CheckSql);
                table.HasCheckConstraint("ck_orders_total", "total_cents >= 0");
            });
            order.Property(o => o.DeliveryAddress).HasMaxLength(200);
            order.Property(o => o.Note).HasMaxLength(500);
            order.HasOne<User>().WithMany().HasForeignKey(o => o.CustomerId).OnDelete(DeleteBehavior.Restrict);
            order.HasOne<Restaurant>().WithMany().HasForeignKey(o => o.RestaurantId).OnDelete(DeleteBehavior.Restrict);
            // "My orders", newest first; and the order board: one restaurant, by status.
            order.HasIndex(o => new { o.CustomerId, o.CreatedAt });
            order.HasIndex(o => new { o.RestaurantId, o.Status });
            order.HasMany(o => o.Lines).WithOne().HasForeignKey(l => l.OrderId);
            order.HasMany(o => o.Events).WithOne().HasForeignKey(e => e.OrderId);
        });
        modelBuilder.Entity<OrderLine>(line =>
        {
            line.ToTable("order_lines", table =>
            {
                table.HasCheckConstraint("ck_order_lines_quantity", "quantity BETWEEN 1 AND 99");
                table.HasCheckConstraint("ck_order_lines_unit_price", "unit_price_cents >= 0");
            });
            line.HasKey(l => new { l.OrderId, l.DishId });
            // No foreign key to the dish: a dish can be deleted, the order keeps its copy.
            line.Property(l => l.DishName).HasMaxLength(100);
        });
        modelBuilder.Entity<OrderEvent>(step =>
        {
            step.ToTable("order_events", table => table.HasCheckConstraint("ck_order_events_status", StatusConverter.CheckSql));
            step.HasKey(e => new { e.OrderId, e.Status });
        });

        modelBuilder.Entity<OutboxMessage>(message =>
        {
            message.ToTable("outbox_messages");
            message.Property(m => m.Type).HasMaxLength(100);
            message.Property(m => m.Payload).HasColumnType("jsonb");
            message.Property(m => m.TraceParent).HasMaxLength(55);
            // The relay only looks for what is not published yet, so the index stays small.
            message.HasIndex(m => m.CreatedAt).HasFilter("published_at IS NULL");
        });

        modelBuilder.Entity<KitchenProcessedMessage>(message =>
        {
            message.ToTable("processed_messages", KitchenSchema);
            message.HasKey(m => m.MessageId).HasName("pk_processed_messages");
            message.Property(m => m.MessageId).ValueGeneratedNever();
        });
        modelBuilder.Entity<DispatchProcessedMessage>(message =>
        {
            message.ToTable("processed_messages", DispatchSchema);
            message.HasKey(m => m.MessageId).HasName("pk_processed_messages");
            message.Property(m => m.MessageId).ValueGeneratedNever();
        });
        modelBuilder.Entity<Courier>(courier =>
        {
            courier.ToTable("couriers", DispatchSchema, table =>
                table.HasCheckConstraint("ck_couriers_delivery_seconds", "delivery_seconds > 0"));
            courier.Property(c => c.Name).HasMaxLength(100);
        });
    }

    /// <summary>A status is stored as text ("on_the_way"): readable in SQL, and safe when the enum's order changes.</summary>
    private sealed class StatusConverter() : ValueConverter<OrderStatus, string>(
        status => ToText(status),
        text => FromText(text))
    {
        public static string CheckSql { get; } =
            $"status IN ({string.Join(", ", Enum.GetValues<OrderStatus>().Select(status => $"'{ToText(status)}'"))})";

        private static string ToText(OrderStatus status) => status switch
        {
            OrderStatus.Placed => "placed",
            OrderStatus.PaymentFailed => "payment_failed",
            OrderStatus.Paid => "paid",
            OrderStatus.Rejected => "rejected",
            OrderStatus.Accepted => "accepted",
            OrderStatus.Preparing => "preparing",
            OrderStatus.Ready => "ready",
            OrderStatus.PickedUp => "picked_up",
            OrderStatus.OnTheWay => "on_the_way",
            OrderStatus.Delivered => "delivered",
            _ => throw new ArgumentOutOfRangeException(nameof(status)),
        };

        private static OrderStatus FromText(string text) =>
            Enum.GetValues<OrderStatus>().First(status => ToText(status) == text);
    }
}

/// <summary>The same options for the services, the migrations and "dotnet ef".</summary>
public static class DishpatchNpgsql
{
    public static DbContextOptionsBuilder UseDishpatchNpgsql(this DbContextOptionsBuilder options, NpgsqlDataSource source) =>
        options.UseNpgsql(source, Configure).UseSnakeCaseNamingConvention();

    public static DbContextOptionsBuilder UseDishpatchNpgsql(this DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(connectionString, Configure).UseSnakeCaseNamingConvention();

    private static void Configure(NpgsqlDbContextOptionsBuilder npgsql) => npgsql
        .SetPostgresVersion(18, 0)
        .MigrationsHistoryTable("migrations_history", DishpatchDbContext.ApiSchema);
}

/// <summary>For "dotnet ef migrations add": it needs the model, not a database.</summary>
internal sealed class DesignTimeFactory : IDesignTimeDbContextFactory<DishpatchDbContext>
{
    public DishpatchDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<DishpatchDbContext>();
        options.UseDishpatchNpgsql("Host=design-time-only");
        return new DishpatchDbContext(options.Options);
    }
}
