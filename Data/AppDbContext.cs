using System.Collections;
using System.Linq.Expressions;
using System.Reflection;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using ReactPosApi.Models;
using ReactPosApi.Services;

namespace ReactPosApi.Data;

public class AppDbContext : DbContext
{
    private readonly int _tenantId;
    private readonly IHttpContextAccessor? _http;

    public AppDbContext(DbContextOptions<AppDbContext> options, ITenantProvider tenantProvider, IHttpContextAccessor? http = null)
        : base(options)
    {
        _tenantId = tenantProvider.TenantId;
        _http = http;
    }

    /// <summary>
    /// Exposed for EF Core query filter parameterization.
    /// EF Core re-evaluates this property per query from the current DbContext instance.
    /// </summary>
    public int CurrentTenantId => _tenantId;

    // Tenants (not tenant-scoped — global table)
    public DbSet<Tenant> Tenants => Set<Tenant>();

    // Lookup tables
    public DbSet<Brand> Brands => Set<Brand>();
    public DbSet<Unit> Units => Set<Unit>();
    public DbSet<Warranty> Warranties => Set<Warranty>();
    public DbSet<StockEntry> StockEntries => Set<StockEntry>();
    public DbSet<Sale> Sales => Set<Sale>();
    public DbSet<SaleItem> SaleItems => Set<SaleItem>();
    public DbSet<SalePayment> SalePayments => Set<SalePayment>();
    public DbSet<SalesReturn> SalesReturns => Set<SalesReturn>();
    public DbSet<SalesReturnItem> SalesReturnItems => Set<SalesReturnItem>();
    public DbSet<Purchase> Purchases => Set<Purchase>();
    public DbSet<PurchaseItem> PurchaseItems => Set<PurchaseItem>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderItem> PurchaseOrderItems => Set<PurchaseOrderItem>();
    public DbSet<TermsConditions> TermsConditions => Set<TermsConditions>();
    public DbSet<TaxType> TaxTypes => Set<TaxType>();
    public DbSet<PurchasePayment> PurchasePayments => Set<PurchasePayment>();
    public DbSet<SupplierPayment> SupplierPayments => Set<SupplierPayment>();
    public DbSet<PurchaseReturn> PurchaseReturns => Set<PurchaseReturn>();
    public DbSet<PurchaseReturnItem> PurchaseReturnItems => Set<PurchaseReturnItem>();
    public DbSet<PurchaseReturnRefund> PurchaseReturnRefunds => Set<PurchaseReturnRefund>();
    public DbSet<FinanceEntry> FinanceEntries => Set<FinanceEntry>();
    public DbSet<Role> Roles => Set<Role>();

    // Inventory
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductImage> ProductImages => Set<ProductImage>();
    public DbSet<ProductPurchasePrice> ProductPurchasePrices => Set<ProductPurchasePrice>();
    /// <summary>Single phones in stock, each with its serial / IMEI (Mobile Stock In)</summary>
    public DbSet<DeviceUnit> DeviceUnits => Set<DeviceUnit>();
    public DbSet<StockWriteOff> StockWriteOffs => Set<StockWriteOff>();
    /// <summary>Pictures of phone models, shared by every company (Services/INVT/PhoneImageCatalog.cs)</summary>
    public DbSet<PhoneModelImage> PhoneModelImages => Set<PhoneModelImage>();

    // Parties (unified: Admin, Manager, User, Customer, Supplier)
    public DbSet<Party> Parties => Set<Party>();

    // Customer addresses

    // Role Permissions
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();

    // Form Field Configurations
    public DbSet<FormFieldConfig> FormFieldConfigs => Set<FormFieldConfig>();

    // Tenant Menu Configuration (hidden menus per tenant)
    public DbSet<TenantMenuConfig> TenantMenuConfigs => Set<TenantMenuConfig>();

    // Finance & Accounting
    public DbSet<ExpenseCategory> ExpenseCategories => Set<ExpenseCategory>();
    public DbSet<Expense> Expenses => Set<Expense>();

    // Double-entry ledger (Database/ACCT/Schema.sql, Services/LedgerPoster.cs)
    public DbSet<LedgerAccount> LedgerAccounts => Set<LedgerAccount>();
    public DbSet<JournalEntry> JournalEntries => Set<JournalEntry>();
    public DbSet<JournalLine> JournalLines => Set<JournalLine>();
    public DbSet<AccountingSettings> AccountingSettings => Set<AccountingSettings>();
    public DbSet<JournalVoucher> JournalVouchers => Set<JournalVoucher>();
    public DbSet<JournalVoucherLine> JournalVoucherLines => Set<JournalVoucherLine>();

    // The offline desktop app (Services/SYST/Sync): its changes waiting for the server, and the server's record of them
    public DbSet<SyncOutboxOp> SyncOutbox => Set<SyncOutboxOp>();
    public DbSet<SyncIdMap> SyncIdMaps => Set<SyncIdMap>();
    public DbSet<SyncSetting> SyncSettings => Set<SyncSetting>();
    public DbSet<SyncAppliedOp> SyncAppliedOps => Set<SyncAppliedOp>();

    /// <summary>
    /// SQLite (the offline desktop app, and the tests) can't add up or compare decimals in a query: amounts are kept
    /// there as REAL and read back as decimal. SQL Server keeps decimal(18,2).
    /// </summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        if (Database.IsSqlite())
        {
            configurationBuilder.Properties<decimal>().HaveConversion<double>();
            configurationBuilder.Properties<decimal?>().HaveConversion<double?>();
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // table names: MODULE_ENTITY, 4 letters each (Data/DbNames.cs); an entity without a name is a mistake
        foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(t => !t.IsOwned()).ToList())
        {
            if (!DbNames.Tables.TryGetValue(entityType.ClrType, out var table))
                throw new InvalidOperationException($"{entityType.ClrType.Name} has no table name in Data/DbNames.cs.");
            modelBuilder.Entity(entityType.ClrType).ToTable(table);
        }

        // ═══════════════════════════════════════════════════════════
        // SOFT DELETE: IsDeleted / DeletedAt / DeletedBy on every table except settings (shadow properties).
        // Declared first: the unique indexes below include DeletedKey.
        // ═══════════════════════════════════════════════════════════
        foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(t => !t.IsOwned() && SoftDelete.Applies(t.ClrType)).ToList())
        {
            var b = modelBuilder.Entity(entityType.ClrType);
            b.Property<bool>(SoftDelete.IsDeleted);
            b.Property<DateTime?>(SoftDelete.DeletedAt);
            b.Property<string?>(SoftDelete.DeletedBy).HasMaxLength(150);
            if (SoftDelete.UniqueKeyTypes.Contains(entityType.ClrType))
                b.Property<int>(SoftDelete.DeletedKey);
        }

        // Category
        modelBuilder.Entity<Category>(e =>
        {
            e.HasIndex(nameof(Category.TenantId), nameof(Category.Slug), SoftDelete.DeletedKey).IsUnique().HasDatabaseName("UX_Categories_TenantId_Slug");
            e.Property(c => c.Status).HasDefaultValue("active");
        });

        // Product
        // one purchase price per product (INVT_PPRC; composite key to the product: Database/INVT/Schema.sql)
        modelBuilder.Entity<ProductPurchasePrice>(e =>
        {
            e.HasOne(x => x.Product).WithOne(p => p.PurchasePriceInfo).HasForeignKey<ProductPurchasePrice>(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.TenantId, x.ProductId }).IsUnique().HasDatabaseName("UX_INVT_PPRC_Product");
        });

        modelBuilder.Entity<Product>(e =>
        {
            e.Property(p => p.Price).HasColumnType("decimal(18,2)");
            e.Property(p => p.DiscountValue).HasColumnType("decimal(18,2)");
            e.Property(p => p.ProductType).HasDefaultValue("single");
        });

        // a phone in stock -> its product (a product with units can't be deleted)
        modelBuilder.Entity<PhoneModelImage>(e => e.HasIndex(x => x.ModelKey).IsUnique().HasDatabaseName("UX_INVT_MIMG_ModelKey"));
        modelBuilder.Entity<DeviceUnit>(e =>
        {
            e.HasOne(d => d.Product).WithMany().HasForeignKey(d => d.ProductId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(d => new { d.TenantId, d.SerialNumber });
            e.HasIndex(d => new { d.TenantId, d.Imei });
            e.HasIndex(d => d.PurchaseId);
            e.HasIndex(d => d.SaleId);
            e.Property(d => d.Status).HasDefaultValue(DeviceUnitStatus.InStock);
        });
        // accessories taken out of stock (their cost is a loss)
        modelBuilder.Entity<StockWriteOff>(e =>
        {
            e.HasOne(w => w.Product).WithMany().HasForeignKey(w => w.ProductId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(w => w.ProductId);
        });

        // ProductImage -> Product
        modelBuilder.Entity<ProductImage>(e =>
        {
            e.HasOne(pi => pi.Product)
             .WithMany(p => p.Images)
             .HasForeignKey(pi => pi.ProductId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        // Party (unified: Admin, Manager, User, Customer, Guarantor, Supplier, Biller, Store, Warehouse, Employee)
        modelBuilder.Entity<Party>(e =>
        {
            e.HasIndex(nameof(Party.TenantId), nameof(Party.Email), nameof(Party.Role), SoftDelete.DeletedKey)
             .IsUnique()
             .HasDatabaseName("UX_Parties_TenantId_Email_Role");
            e.Property(p => p.Role).HasDefaultValue("Customer");
            e.Property(p => p.Status).HasDefaultValue("active");
            e.Property(p => p.IsActive).HasDefaultValue(true);
        });

        // Sale
        modelBuilder.Entity<Sale>(e =>
        {
            e.HasOne(s => s.Customer)
             .WithMany()
             .HasForeignKey(s => s.CustomerId)
             .OnDelete(DeleteBehavior.SetNull);
            e.Property(s => s.GrandTotal).HasColumnType("decimal(18,2)");
            e.Property(s => s.Paid).HasColumnType("decimal(18,2)");
            e.Property(s => s.Due).HasColumnType("decimal(18,2)");
            e.Property(s => s.OrderTax).HasColumnType("decimal(18,2)");
            e.Property(s => s.Discount).HasColumnType("decimal(18,2)");
            e.Property(s => s.Shipping).HasColumnType("decimal(18,2)");
        });

        // SaleItem -> Sale
        modelBuilder.Entity<SaleItem>(e =>
        {
            e.HasOne(i => i.Sale)
             .WithMany(s => s.Items)
             .HasForeignKey(i => i.SaleId)
             .OnDelete(DeleteBehavior.Cascade);
            e.Property(i => i.PurchasePrice).HasColumnType("decimal(18,2)");
            e.Property(i => i.Discount).HasColumnType("decimal(18,2)");
            e.Property(i => i.TaxPercent).HasColumnType("decimal(8,4)");
            e.Property(i => i.TaxAmount).HasColumnType("decimal(18,2)");
            e.Property(i => i.UnitCost).HasColumnType("decimal(18,2)");
            e.Property(i => i.TotalCost).HasColumnType("decimal(18,2)");
        });

        // SalePayment -> Sale
        modelBuilder.Entity<SalePayment>(e =>
        {
            e.HasOne(p => p.Sale)
             .WithMany(s => s.Payments)
             .HasForeignKey(p => p.SaleId)
             .OnDelete(DeleteBehavior.Cascade);
            e.Property(p => p.ReceivedAmount).HasColumnType("decimal(18,2)");
            e.Property(p => p.PayingAmount).HasColumnType("decimal(18,2)");
        });

        // SalesReturn
        modelBuilder.Entity<SalesReturn>(e =>
        {
            e.HasOne(r => r.Customer)
             .WithMany()
             .HasForeignKey(r => r.CustomerId)
             .OnDelete(DeleteBehavior.SetNull);
            e.Property(r => r.OrderTax).HasColumnType("decimal(18,2)");
            e.Property(r => r.Discount).HasColumnType("decimal(18,2)");
            e.Property(r => r.Shipping).HasColumnType("decimal(18,2)");
            e.Property(r => r.GrandTotal).HasColumnType("decimal(18,2)");
            e.Property(r => r.Paid).HasColumnType("decimal(18,2)");
            e.Property(r => r.Due).HasColumnType("decimal(18,2)");
        });

        // SalesReturnItem -> SalesReturn
        modelBuilder.Entity<SalesReturnItem>(e =>
        {
            e.HasOne(i => i.SalesReturn)
             .WithMany(r => r.Items)
             .HasForeignKey(i => i.SalesReturnId)
             .OnDelete(DeleteBehavior.Cascade);
            e.Property(i => i.NetUnitPrice).HasColumnType("decimal(18,2)");
            e.Property(i => i.Discount).HasColumnType("decimal(18,2)");
            e.Property(i => i.TaxPercent).HasColumnType("decimal(8,4)");
            e.Property(i => i.Subtotal).HasColumnType("decimal(18,2)");
        });

        // PurchaseItem -> Purchase & Product (FK for inventory sync)
        modelBuilder.Entity<PurchaseItem>(e =>
        {
            e.HasOne(pi => pi.Purchase)
             .WithMany(p => p.Items)
             .HasForeignKey(pi => pi.PurchaseId)
             .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(pi => pi.Product)
             .WithMany()
             .HasForeignKey(pi => pi.ProductId)
             .OnDelete(DeleteBehavior.SetNull);
        });

        // PurchaseOrder -> items (receipts become Purchases with PurchaseOrderId)
        // one terms & conditions document per tenant
        modelBuilder.Entity<TermsConditions>(e => e.HasIndex(t => t.TenantId).IsUnique());
        modelBuilder.Entity<TaxType>(e => e.HasIndex(nameof(TaxType.TenantId), nameof(TaxType.Name), SoftDelete.DeletedKey).IsUnique().HasDatabaseName("UX_TaxTypes_TenantId_Name"));
        modelBuilder.Entity<Role>(e => e.HasIndex(nameof(Role.TenantId), nameof(Role.Name), SoftDelete.DeletedKey).IsUnique().HasDatabaseName("UX_Roles_TenantId_Name"));
        modelBuilder.Entity<PurchasePayment>(e => { e.HasIndex(p => p.PurchaseId); e.HasIndex(p => p.PurchaseOrderId); e.HasIndex(p => p.SupplierPaymentId); });
        // payments to a supplier on account (Database/PRCH/Schema.sql adds the table to databases made before it)
        modelBuilder.Entity<SupplierPayment>(e => e.HasIndex(p => new { p.TenantId, p.SupplierName }));
        // goods sent back to the supplier from a received purchase
        modelBuilder.Entity<PurchaseReturn>(e =>
        {
            e.HasIndex(nameof(PurchaseReturn.TenantId), nameof(PurchaseReturn.Reference), SoftDelete.DeletedKey).IsUnique().HasDatabaseName("UX_PurchaseReturns_TenantId_Reference");
            e.HasIndex(r => r.PurchaseId);
            e.HasMany(r => r.Items).WithOne(i => i.PurchaseReturn).HasForeignKey(i => i.PurchaseReturnId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(r => r.Refunds).WithOne(i => i.PurchaseReturn).HasForeignKey(i => i.PurchaseReturnId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PurchaseOrder>(e =>
        {
            e.HasIndex(nameof(PurchaseOrder.TenantId), nameof(PurchaseOrder.PoNumber), SoftDelete.DeletedKey).IsUnique().HasDatabaseName("UX_PurchaseOrders_TenantId_PoNumber");
            e.Property(po => po.Status).HasDefaultValue(PurchaseOrderStatus.Draft);
        });
        modelBuilder.Entity<PurchaseOrderItem>(e =>
        {
            e.HasOne(i => i.PurchaseOrder).WithMany(po => po.Items).HasForeignKey(i => i.PurchaseOrderId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(i => i.Product).WithMany().HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<Purchase>(e => e.HasIndex(p => p.PurchaseOrderId));

        // RolePermission
        modelBuilder.Entity<RolePermission>(e =>
        {
            e.HasIndex(rp => new { rp.TenantId, rp.Role, rp.MenuKey }).IsUnique();
        });

        // FormFieldConfig
        modelBuilder.Entity<FormFieldConfig>(e =>
        {
            e.HasIndex(f => new { f.TenantId, f.FormName, f.FieldName }).IsUnique();
            e.Property(f => f.IsVisible).HasDefaultValue(true);
        });

        // TenantMenuConfig
        modelBuilder.Entity<TenantMenuConfig>(e =>
        {
            e.HasIndex(c => new { c.TenantId, c.MenuKey }).IsUnique();
        });

        // Ledger: keys only - the composite foreign keys and unique keys are in Database/ACCT/Schema.sql
        // keyed by the company: the value is the company's id, never generated (SQL Server would make it IDENTITY)
        modelBuilder.Entity<AccountingSettings>(e => { e.HasKey(x => x.TenantId); e.Property(x => x.TenantId).ValueGeneratedNever(); });
        modelBuilder.Entity<JournalEntry>(e => e.HasMany(x => x.Lines).WithOne(l => l.JournalEntry).HasForeignKey(l => l.JournalEntryId).OnDelete(DeleteBehavior.Cascade));
        modelBuilder.Entity<JournalVoucher>(e => e.HasMany(x => x.Lines).WithOne(l => l.JournalVoucher).HasForeignKey(l => l.JournalVoucherId).OnDelete(DeleteBehavior.Cascade));

        // offline desktop app: a row added offline has one id on the server
        modelBuilder.Entity<SyncIdMap>(e => e.HasIndex(x => x.LocalId).IsUnique());
        modelBuilder.Entity<SyncOutboxOp>(e => e.HasIndex(x => x.OpId).IsUnique());

        // Finance & Accounting
        modelBuilder.Entity<Expense>(e =>
        {
            e.HasOne(x => x.ExpenseCategory).WithMany(c => c.Expenses).HasForeignKey(x => x.ExpenseCategoryId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Amount).HasColumnType("decimal(18,2)");
        });

        // ═══════════════════════════════════════════════════════════
        // MULTI-TENANCY + SOFT DELETE: Apply global query filters dynamically
        //   tenant tables:            e => e.TenantId == CurrentTenantId && !e.IsDeleted
        //   soft-deleted, no tenant:  e => !e.IsDeleted
        // ═══════════════════════════════════════════════════════════
        // For every entity implementing ITenantEntity, add a query filter:
        //   e => e.TenantId == this.CurrentTenantId
        // EF Core parameterizes the DbContext property reference, so the
        // filter evaluates CurrentTenantId from the CURRENT DbContext instance
        // on every query, even though the model is cached.
        var efProperty = typeof(EF).GetMethod(nameof(EF.Property))!.MakeGenericMethod(typeof(bool));
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            var isTenant = typeof(ITenantEntity).IsAssignableFrom(entityType.ClrType);
            var isSoft = !entityType.IsOwned() && SoftDelete.Applies(entityType.ClrType);
            if (!isTenant && !isSoft)
                continue;

            var parameter = Expression.Parameter(entityType.ClrType, "e");
            Expression? body = null;
            if (isTenant)
            {
                var tenantIdProperty = Expression.Property(parameter, nameof(ITenantEntity.TenantId));
                var currentTenantId = Expression.Property(
                    Expression.Constant(this),
                    nameof(CurrentTenantId)
                );
                body = Expression.Equal(tenantIdProperty, currentTenantId);
            }
            if (isSoft)
            {
                var notDeleted = Expression.Not(Expression.Call(efProperty, parameter, Expression.Constant(SoftDelete.IsDeleted)));
                body = body == null ? notDeleted : Expression.AndAlso(body, notDeleted);
            }
            entityType.SetQueryFilter(Expression.Lambda(body!, parameter));
        }
    }

    // ═══════════════════════════════════════════════════════════
    // MULTI-TENANCY: Auto-set TenantId on new entities
    // ═══════════════════════════════════════════════════════════
    public override int SaveChanges(bool acceptAllChangesOnSuccess) =>
        SaveChangesAsync(acceptAllChangesOnSuccess).GetAwaiter().GetResult();

    public override async Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        SetTenantIdOnNewEntities();
        ApplySoftDeletes();
        // the ledger: documents that move money or stock post their journal entry in the same transaction
        var touched = _posting || _tenantId <= 0 ? null : LedgerPoster.Collect(this);
        if (touched == null || touched.IsEmpty) return await SaveTracedAsync(acceptAllChangesOnSuccess, cancellationToken);
        var ownTransaction = Database.CurrentTransaction == null ? await Database.BeginTransactionAsync(cancellationToken) : null;
        try
        {
            var saved = await SaveTracedAsync(acceptAllChangesOnSuccess, cancellationToken);
            await new LedgerPoster(this).SyncAsync(touched, cancellationToken);
            if (ownTransaction != null) await ownTransaction.CommitAsync(cancellationToken);
            return saved;
        }
        finally
        {
            if (ownTransaction != null) await ownTransaction.DisposeAsync();
        }
    }

    /// <summary>True while the ledger itself is being saved (its own saves don't post again)</summary>
    private bool _posting;
    internal async Task SaveLedgerAsync(CancellationToken ct)
    {
        _posting = true;
        try { await SaveTracedAsync(true, ct); }
        finally { _posting = false; }
    }

    /// <summary>
    /// The save itself. While a change is recorded for sync (the desktop app) or applied from it (the server), its
    /// record goes in with the first save - in the same transaction - and the rows the save adds are noted, so the
    /// desktop's ids can be matched to the server's (Services/SYST/Sync/SyncSaveHook.cs).
    /// </summary>
    private async Task<int> SaveTracedAsync(bool acceptAllChangesOnSuccess, CancellationToken ct)
    {
        var hook = Services.Sync.SyncSaveHook.From(_http?.HttpContext);
        if (hook == null) return await base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
        var added = Services.Sync.SyncSaveHook.Added(this);
        hook.BeforeSave(this);
        var saved = await base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
        hook.AfterSave(added);
        return saved;
    }

    // ═══════════════════════════════════════════════════════════
    // SOFT DELETE: a removed record is marked deleted instead (and so are the records that
    // a real delete would have removed with it - sale lines, payments ...)
    // ═══════════════════════════════════════════════════════════
    private void ApplySoftDeletes()
    {
        var done = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = DeletedSoftEntries(done);
        if (pending.Count == 0) return;

        // 1) follow the relationships like a real delete would
        while (pending.Count > 0)
        {
            foreach (var entry in pending)
            {
                done.Add(entry.Entity);
                foreach (var fk in entry.Metadata.GetReferencingForeignKeys())
                {
                    if (!IsSoft(fk.DeclaringEntityType)) continue;   // settings tables are not linked to business records
                    switch (fk.DeleteBehavior)
                    {
                        case DeleteBehavior.Cascade:
                        case DeleteBehavior.ClientCascade:
                            foreach (var dependent in LoadDependents(entry, fk))
                            {
                                var d = Entry(dependent);
                                if (d.State is EntityState.Unchanged or EntityState.Modified) d.State = EntityState.Deleted;
                            }
                            break;
                        case DeleteBehavior.Restrict:
                        case DeleteBehavior.NoAction:
                        case DeleteBehavior.ClientNoAction:
                            // a real delete would be refused by the database while something still uses the record
                            if (LoadDependents(entry, fk).Any(x => Entry(x).State is not (EntityState.Deleted or EntityState.Detached)))
                                throw new DbUpdateException($"This {entry.Metadata.ClrType.Name} is still used by {fk.DeclaringEntityType.ClrType.Name} records and can't be deleted.");
                            break;
                        // SetNull / ClientSetNull: the record is only hidden, so the links to it can stay as they are
                    }
                }
            }
            pending = DeletedSoftEntries(done);
        }

        // 2) turn every delete into an update that only marks the record
        var now = AppClock.UtcNow;
        var by = _http?.HttpContext?.User?.FindFirstValue(ClaimTypes.Name);
        if (by is { Length: > 150 }) by = by[..150];
        foreach (var entry in ChangeTracker.Entries().Where(e => e.State == EntityState.Deleted && IsSoft(e.Metadata)).ToList())
        {
            entry.State = EntityState.Modified;
            foreach (var p in entry.Properties) p.IsModified = false;   // the row stays as it was
            SetMark(entry, SoftDelete.IsDeleted, true);
            SetMark(entry, SoftDelete.DeletedAt, now);
            SetMark(entry, SoftDelete.DeletedBy, by ?? "system");
            var pk = entry.Metadata.FindPrimaryKey();
            if (entry.Metadata.FindProperty(SoftDelete.DeletedKey) != null && pk?.Properties.Count == 1
                && entry.Property(pk.Properties[0].Name).CurrentValue is int id)
                SetMark(entry, SoftDelete.DeletedKey, id);
        }
    }

    private static void SetMark(EntityEntry entry, string property, object value)
    {
        var p = entry.Property(property);
        p.CurrentValue = value;
        p.IsModified = true;
    }

    private static bool IsSoft(IReadOnlyEntityType t) => !t.IsOwned() && SoftDelete.Applies(t.ClrType) && t.FindProperty(SoftDelete.IsDeleted) != null;

    private List<EntityEntry> DeletedSoftEntries(HashSet<object> done) =>
        ChangeTracker.Entries().Where(e => e.State == EntityState.Deleted && IsSoft(e.Metadata) && !done.Contains(e.Entity)).ToList();

    /// <summary>The live records that point at this one through the given relationship (loaded if needed)</summary>
    private List<object> LoadDependents(EntityEntry principal, IForeignKey fk)
    {
        var nav = fk.PrincipalToDependent;
        if (nav != null)
        {
            if (nav.IsCollection)
            {
                var c = principal.Collection(nav.Name);
                if (!c.IsLoaded) c.Load();
                return (c.CurrentValue as IEnumerable)?.Cast<object>().ToList() ?? new List<object>();
            }
            var r = principal.Reference(nav.Name);
            if (!r.IsLoaded) r.Load();
            return r.CurrentValue == null ? new List<object>() : new List<object> { r.CurrentValue };
        }
        // no navigation: query the dependent table by its foreign key
        if (fk.Properties.Count != 1 || fk.PrincipalKey.Properties.Count != 1) return new List<object>();
        var keyValue = principal.Property(fk.PrincipalKey.Properties[0].Name).CurrentValue;
        if (keyValue == null) return new List<object>();
        var clr = fk.DeclaringEntityType.ClrType;
        var setMethod = typeof(DbContext).GetMethods().First(m => m.Name == nameof(Set) && m.IsGenericMethod && m.GetParameters().Length == 0).MakeGenericMethod(clr);
        var set = (IQueryable)setMethod.Invoke(this, null)!;
        var param = Expression.Parameter(clr, "d");
        var propType = fk.Properties[0].ClrType;
        var efProp = typeof(EF).GetMethod(nameof(EF.Property))!.MakeGenericMethod(propType);
        var cmp = Expression.Equal(Expression.Call(efProp, param, Expression.Constant(fk.Properties[0].Name)), Expression.Constant(keyValue, propType));
        var where = Expression.Call(typeof(Queryable), nameof(Queryable.Where), new[] { clr }, set.Expression, Expression.Lambda(cmp, param));
        return set.Provider.CreateQuery(where).Cast<object>().ToList();
    }


    private void SetTenantIdOnNewEntities()
    {
        foreach (var entry in ChangeTracker.Entries<ITenantEntity>())
        {
            if (entry.State == EntityState.Added && entry.Entity.TenantId == 0 && _tenantId > 0)
            {
                entry.Entity.TenantId = _tenantId;
            }
        }
    }
}
