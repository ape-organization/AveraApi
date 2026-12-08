using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using PharmacyAPI.Models;
using PharmacyAPI.Models.Authentication;

namespace PharmacyAPI.Data
{
    public class PharmacyDbContext
        : IdentityDbContext<ApplicationUser, ApplicationRole, string>
    {
        public PharmacyDbContext(
            DbContextOptions<PharmacyDbContext> options)
            : base(options)
        {
        }

        public DbSet<Product> Products { get; set; } = null!;
        public DbSet<WebsiteVisit> websiteVisits { get; set; }
        public DbSet<Category> Categories { get; set; } = null!;
        public DbSet<Order> Orders { get; set; } = null!;
        public DbSet<OrderItem> OrderItems { get; set; } = null!;
        public DbSet<Cart> Carts { get; set; } = null!;
        public DbSet<Slider> Sliders { get; set; } = null!;
        public DbSet<CartItem> CartItems { get; set; } = null!;
        public DbSet<Client> Clients { get; set; } = null!;
        public DbSet<SubCategory> SubCategories { get; set; } = null!;
        public DbSet<Brand> Brand { get; set; }
        public DbSet<StockTransaction> StockTransactions { get; set; } = null!;
        public DbSet<StockTransactionItem> StockTransactionItems { get; set; } = null!;
        public DbSet<Expense> Expenses { get; set; } = null!;
        public DbSet<CashMovement> CashMovements { get; set; } = null!;

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<WebsiteVisit>(entity =>
            {
                entity.HasKey(x => x.Id);

                entity.Property(x => x.VisitorId)
                    .IsRequired()
                    .HasMaxLength(100);

                entity.Property(x => x.VisitedAt)
                    .IsRequired();

                entity.HasIndex(x => new
                {
                    x.VisitedAt,
                    x.VisitorId
                });

                // RecordVisit looks up one visitor within a date range.
                entity.HasIndex(x => new
                {
                    x.VisitorId,
                    x.VisitedAt
                });
            });
            base.OnModelCreating(modelBuilder);

            // ============================================
            // Identity Roles
            // ============================================

            modelBuilder.Entity<ApplicationRole>().HasData(
                new ApplicationRole
                {
                    Id = "role-user",
                    Name = "User",
                    NormalizedName = "USER",
                    ConcurrencyStamp =
                        "11111111-1111-1111-1111-111111111111"
                },
                new ApplicationRole
                {
                    Id = "role-admin",
                    Name = "Admin",
                    NormalizedName = "ADMIN",
                    ConcurrencyStamp =
                        "22222222-2222-2222-2222-222222222222"
                }
            );


            // ============================================
            // Category -> SubCategory
            // ============================================

            modelBuilder.Entity<Category>()
                .HasMany(c => c.SubCategories)
                .WithOne(sc => sc.Category)
                .HasForeignKey(sc => sc.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);


            // ============================================
            // Product <-> SubCategory
            // ============================================

            modelBuilder.Entity<Product>()
                .HasMany(p => p.SubCategories)
                .WithMany(sc => sc.Products)
                .UsingEntity(j => j.ToTable("ProductSubCategories"));

            modelBuilder.Entity<Product>()
    .HasOne(p => p.Brand)
    .WithMany(b => b.Products)
    .HasForeignKey(p => p.BrandId)
    .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Product>()
    .Property(p => p.DiscountPercentage)
    .HasPrecision(5, 2);

            modelBuilder.Entity<Product>()
                .Property(p => p.DiscountBeforeBrandDiscount)
                .HasPrecision(5, 2);

            modelBuilder.Entity<Brand>()
                .Property(b => b.DiscountPercentage)
                .HasPrecision(5, 2);


            // ============================================
            // Client
            // ============================================

            modelBuilder.Entity<Client>()
                .HasIndex(x => x.PhoneNumber)
                .IsUnique();

            modelBuilder.Entity<Client>()
                .HasMany(x => x.Orders)
                .WithOne(x => x.Client)
                .HasForeignKey(x => x.ClientId)
                .OnDelete(DeleteBehavior.Restrict);


            // ============================================
            // Order -> OrderItems
            // ============================================

            modelBuilder.Entity<Order>()
                .HasMany(o => o.Items)
                .WithOne(i => i.Order)
                .HasForeignKey(i => i.OrderId)
                .OnDelete(DeleteBehavior.Cascade);


            // ============================================
            // Product -> OrderItems
            // ============================================

            modelBuilder.Entity<Product>()
                .HasMany(p => p.OrderItems)
                .WithOne(i => i.Product)
                .HasForeignKey(i => i.ProductId)
                .OnDelete(DeleteBehavior.Restrict);


            // ============================================
            // StockTransaction -> Items
            // ============================================

            modelBuilder.Entity<StockTransaction>()
                .HasMany(t => t.Items)
                .WithOne(i => i.StockTransaction)
                .HasForeignKey(i => i.StockTransactionId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<StockTransaction>()
                .Property(t => t.SupplierName)
                .HasMaxLength(200);

            modelBuilder.Entity<StockTransaction>()
                .Property(t => t.Notes)
                .HasMaxLength(1000);

            modelBuilder.Entity<StockTransactionItem>()
                .HasOne(i => i.Product)
                .WithMany(p => p.StockTransactionItems)
                .HasForeignKey(i => i.ProductId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<StockTransactionItem>()
                .Property(i => i.UnitCost)
                .HasPrecision(18, 2);

            // Remaining-stock query sums quantities per product.
            modelBuilder.Entity<StockTransactionItem>()
                .HasIndex(i => i.ProductId)
                .IncludeProperties(i => i.Quantity);


            // ============================================
            // Expenses & Cash
            // ============================================

            modelBuilder.Entity<Expense>(entity =>
            {
                entity.Property(x => x.Amount)
                    .HasPrecision(18, 2);

                entity.Property(x => x.Category)
                    .IsRequired()
                    .HasMaxLength(100);

                entity.Property(x => x.Description)
                    .HasMaxLength(500);

                // Monthly totals filter by date.
                entity.HasIndex(x => x.ExpenseDate)
                    .IncludeProperties(x => new { x.Amount, x.Category });
            });

            modelBuilder.Entity<CashMovement>(entity =>
            {
                entity.Property(x => x.Amount)
                    .HasPrecision(18, 2);

                entity.Property(x => x.Notes)
                    .HasMaxLength(500);

                entity.HasIndex(x => x.MovementDate);
            });


            // ============================================
            // SubCategory Query Filter
            // ============================================

            modelBuilder.Entity<SubCategory>()
                .HasQueryFilter(sc => !sc.IsDeleted);


            // ============================================
            // Decimal Precision
            // ============================================

            modelBuilder.Entity<Product>()
                .Property(p => p.Price)
                .HasPrecision(18, 2);

            modelBuilder.Entity<Order>()
                .Property(o => o.TotalAmount)
                .HasPrecision(18, 2);

            modelBuilder.Entity<OrderItem>()
                .Property(i => i.UnitPrice)
                .HasPrecision(18, 2);
            //============================================
            // indexes
            //============================================
            modelBuilder.Entity<Order>()
    .HasIndex(x => new
    {
        x.Status,
        x.OrderDate
    });

            modelBuilder.Entity<OrderItem>()
                .HasIndex(x => new
                {
                    x.ProductId,
                    x.OrderId
                });

            // Almost every product listing filters !IsDeleted and sorts by CreatedAt.
            modelBuilder.Entity<Product>()
                .HasIndex(x => new
                {
                    x.IsDeleted,
                    x.CreatedAt
                });

            // ============================================
            // Seed Categories
            // ============================================

            modelBuilder.Entity<Category>().HasData(
                new Category
                {
                    Id = 1,
                    NameEn = "Pain Relief",
                    NameAr = "الالام ",
                },
                new Category
                {
                    Id = 2,
                    NameEn = "Vitamins",
                    NameAr = "فيتامينات",
                },
                new Category
                {
                    Id = 3,
                    NameEn = "First Aid",
                    NameAr = "اسعافات اوليه",
                }
            );
           
        }
    }
}