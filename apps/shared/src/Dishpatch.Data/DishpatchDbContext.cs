using Dishpatch.Data.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Npgsql;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Dishpatch.Data;

/// <summary>
/// Every table of every service, so one "migrate" builds the whole database. What a service can
/// really reach is decided by its database role, not by this class.
/// </summary>
public sealed class DishpatchDbContext(DbContextOptions<DishpatchDbContext> options) : DbContext(options)
{
    public DbSet<Restaurant> Restaurants => Set<Restaurant>();

    public DbSet<Dish> Dishes => Set<Dish>();

    public DbSet<User> Users => Set<User>();

    public DbSet<Order> Orders => Set<Order>();

    public DbSet<CartItem> CartItems => Set<CartItem>();

    public DbSet<PaymentSettlement> Settlements => Set<PaymentSettlement>();

    public DbSet<KitchenTicket> KitchenTickets => Set<KitchenTicket>();

    public DbSet<Delivery> Deliveries => Set<Delivery>();

    public DbSet<Courier> Couriers => Set<Courier>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<OrderStatus>().HaveConversion<EnumText.Converter<OrderStatus>>().HaveMaxLength(20);
        configurationBuilder.Properties<TicketStatus>().HaveConversion<EnumText.Converter<TicketStatus>>().HaveMaxLength(20);
        configurationBuilder.Properties<DeliveryStatus>().HaveConversion<EnumText.Converter<DeliveryStatus>>().HaveMaxLength(20);
        configurationBuilder.Properties<SettlementAction>().HaveConversion<EnumText.Converter<SettlementAction>>().HaveMaxLength(20);
        configurationBuilder.Properties<PaymentFailure>().HaveConversion<EnumText.Converter<PaymentFailure>>().HaveMaxLength(20);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(DatabaseSchemas.Api);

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
                table.HasCheckConstraint("ck_orders_status", EnumText.CheckSql<OrderStatus>("status"));
                table.HasCheckConstraint("ck_orders_payment_failure", EnumText.CheckSql<PaymentFailure>("payment_failure"));
                table.HasCheckConstraint("ck_orders_total", "total_cents >= 0");
            });
            order.Property(o => o.PaymentId).HasMaxLength(100);
            order.HasIndex(o => new { o.CustomerId, o.CheckoutId }).IsUnique();
            order.Property(o => o.DeliveryAddress).HasMaxLength(200);
            order.Property(o => o.Note).HasMaxLength(500);
            order.HasOne<User>().WithMany().HasForeignKey(o => o.CustomerId).OnDelete(DeleteBehavior.Restrict);
            order.HasOne<Restaurant>().WithMany().HasForeignKey(o => o.RestaurantId).OnDelete(DeleteBehavior.Restrict);
            // "My orders", newest first; and the order board: one restaurant, by status.
            order.HasIndex(o => new { o.CustomerId, o.CreatedAt });
            order.HasIndex(o => new { o.RestaurantId, o.Status });
            // The admin's overview of a day; and the abandoned orders.
            order.HasIndex(o => o.CreatedAt);
            order.HasIndex(o => o.CreatedAt, "placed").HasFilter("status = 'placed'").HasDatabaseName("ix_orders_placed");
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
            step.ToTable("order_events", table => table.HasCheckConstraint("ck_order_events_status", EnumText.CheckSql<OrderStatus>("status")));
            step.HasKey(e => new { e.OrderId, e.Status });
        });

        modelBuilder.Entity<CartItem>(item =>
        {
            item.ToTable("cart_items", table => table.HasCheckConstraint("ck_cart_items_quantity", "quantity BETWEEN 1 AND 99"));
            item.HasKey(i => new { i.CustomerId, i.DishId });
            item.HasOne<User>().WithMany().HasForeignKey(i => i.CustomerId);
            // A dish that leaves the menu leaves the carts too.
            item.HasOne<Dish>().WithMany().HasForeignKey(i => i.DishId);
        });

        MapOutbox<ApiOutboxMessage>(modelBuilder, DatabaseSchemas.Api);
        MapOutbox<KitchenOutboxMessage>(modelBuilder, DatabaseSchemas.Kitchen);
        MapOutbox<DispatchOutboxMessage>(modelBuilder, DatabaseSchemas.Dispatch);

        modelBuilder.Entity<KitchenTicket>(ticket =>
        {
            ticket.ToTable("tickets", DatabaseSchemas.Kitchen, table =>
                table.HasCheckConstraint("ck_tickets_status", EnumText.CheckSql<TicketStatus>("status")));
            MapWork(ticket);
        });
        modelBuilder.Entity<Delivery>(delivery =>
        {
            delivery.ToTable("deliveries", DatabaseSchemas.Dispatch, table =>
                table.HasCheckConstraint("ck_deliveries_status", EnumText.CheckSql<DeliveryStatus>("status")));
            MapWork(delivery);
            delivery.HasOne<Courier>().WithMany().HasForeignKey(d => d.CourierId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<PaymentSettlement>(settlement =>
        {
            settlement.ToTable("payment_settlements", table =>
                table.HasCheckConstraint("ck_payment_settlements_action", EnumText.CheckSql<SettlementAction>("action")));
            settlement.HasKey(s => s.OrderId);
            settlement.HasOne<Order>().WithOne().HasForeignKey<PaymentSettlement>(s => s.OrderId);
            settlement.Property(s => s.TraceParent).HasMaxLength(55);
            settlement.HasIndex(s => s.NextTryAt).HasFilter("next_try_at IS NOT NULL");
        });

        modelBuilder.Entity<Courier>(courier =>
        {
            courier.ToTable("couriers", DatabaseSchemas.Dispatch, table =>
                table.HasCheckConstraint("ck_couriers_delivery_seconds", "delivery_seconds > 0"));
            courier.Property(c => c.Name).HasMaxLength(100);
        });
    }
    private static void MapWork<TWork>(EntityTypeBuilder<TWork> work)
        where TWork : SimulatedWork
    {
        work.HasKey(w => w.OrderId);
        work.Property(w => w.OrderId).ValueGeneratedNever();
        work.Property(w => w.TraceParent).HasMaxLength(55);
        // The worker only looks for rows with a next step, so the index stays small.
        work.HasIndex(w => w.NextStepAt).HasFilter("next_step_at IS NOT NULL");
    }

    private static void MapOutbox<TMessage>(ModelBuilder modelBuilder, string schema)
        where TMessage : OutboxMessage => modelBuilder.Entity<TMessage>(message =>
        {
            message.ToTable("outbox_messages", schema);
            message.HasKey(m => m.Id).HasName("pk_outbox_messages");
            message.Property(m => m.Type).HasMaxLength(100);
            message.Property(m => m.Payload).HasColumnType("jsonb");
            message.Property(m => m.TraceParent).HasMaxLength(55);
            // The relay only looks for what is not sent yet, so the index stays small.
            message.HasIndex(m => m.CreatedAt).HasFilter("published_at IS NULL").HasDatabaseName("ix_outbox_messages_created_at");
        });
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
        .MigrationsHistoryTable("migrations_history", DatabaseSchemas.Api);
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
