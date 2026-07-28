using Microsoft.EntityFrameworkCore;
using Project.DataLayer.Context;
using Project.DataLayer.Models;

namespace Project.DataLayer.Repository
{
    public class InventoryRepository : IInventoryRepository
    {
        private readonly AppDbContext _context;

        public InventoryRepository(AppDbContext context)
        {
            _context = context;
        }

        public async Task<List<Inventory>> GetAllAsync(string? query)
        {
            var q = _context.Inventories
                .Include(i => i.Variant)
                    .ThenInclude(v => v.Product)
                .Include(i => i.Variant)
                    .ThenInclude(v => v.Size)
                .Include(i => i.Variant)
                    .ThenInclude(v => v.Color)
                .Where(i => i.Variant != null && i.Variant.DeletedAt == null
                    && i.Variant.Product != null && i.Variant.Product.DeletedAt == null)
                .AsQueryable();
            //Loc soft dellete
            if (!string.IsNullOrWhiteSpace(query))
            {
                q = q.Where(i =>
                    (i.Variant != null && i.Variant.Product != null && i.Variant.Product.ProductName != null && i.Variant.Product.ProductName.Contains(query)) ||
                    (i.Variant != null && i.Variant.Sku != null && i.Variant.Sku.Contains(query)));
            }

            return await q.OrderBy(i => i.Variant!.Product!.ProductName).ToListAsync();
        }

        public async Task<Inventory?> GetByVariantIdAsync(int variantId)
        {
            return await _context.Inventories
                .Include(i => i.Variant)
                    .ThenInclude(v => v!.Product)
                .Include(i => i.Variant)
                    .ThenInclude(v => v!.Size)
                .Include(i => i.Variant)
                    .ThenInclude(v => v!.Color)
                .FirstOrDefaultAsync(i => i.VariantId == variantId);
        }

        public async Task<List<InventoryTransaction>> GetHistoryAsync()
        {
            return await _context.InventoryTransactions
                .Include(t => t.Variant)
                    .ThenInclude(v => v.Product)
                .Include(t => t.Variant)
                    .ThenInclude(v => v.Size)
                .Include(t => t.Variant)
                    .ThenInclude(v => v.Color)
                .OrderByDescending(t => t.CreatedAt)
                .ToListAsync();
        }

        public async Task AddTransactionAsync(InventoryTransaction transaction)
        {
            await _context.InventoryTransactions.AddAsync(transaction);
        }

        public async Task<List<Product>> GetProductsWithVariantsAsync()
        {
            return await _context.Products
                .Include(p => p.ProductVariants.Where(v => v.DeletedAt == null))
                    .ThenInclude(v => v.Size)
                .Include(p => p.ProductVariants.Where(v => v.DeletedAt == null))
                    .ThenInclude(v => v.Color)
                .Where(p => p.DeletedAt == null)
                .OrderBy(p => p.ProductName)
                .ToListAsync();
        }

        public async Task SaveChangesAsync()
        {
            await _context.SaveChangesAsync();
        }
    }
}
