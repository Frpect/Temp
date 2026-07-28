using Project.ApplicationLogic.DTOs;
using Project.DataLayer.Models;
using Project.DataLayer.Repository;

namespace Project.ApplicationLogic.Service
{
    public class InventoryService : IInventoryService
    {
        private readonly IInventoryRepository _repo;
        private readonly IUserRepository _userRepo;

        public InventoryService(IInventoryRepository repo, IUserRepository userRepo)
        {
            _repo = repo;
            _userRepo = userRepo;
        }

        public async Task<List<InventoryResponse>> GetAllAsync(string? query)
        {
            var items = await _repo.GetAllAsync(query);

            return items.Select(i => new InventoryResponse
            {
                InventoryId = i.InventoryId,
                VariantId = i.VariantId ?? 0,
                ProductId = i.Variant?.ProductId ?? 0,
                ProductName = i.Variant?.Product?.ProductName ?? string.Empty,
                Sku = i.Variant?.Sku ?? string.Empty,
                Size = i.Variant?.Size?.SizeName ?? string.Empty,
                Color = i.Variant?.Color?.ColorName ?? string.Empty,
                Quantity = i.Quantity ?? 0,
                LastUpdated = i.LastUpdated
            }).ToList();
        }

        public async Task<List<InventoryTransactionResponse>> GetHistoryAsync()
        {
            var transactions = await _repo.GetHistoryAsync();

            return transactions.Select(t => 
            {
                var note = t.Note ?? string.Empty;
                var parsed = SplitNote(note);
                var quantity = t.Quantity ?? 0;
                var type = t.Type ?? string.Empty;
                // If type is Export, make quantity negative
                if (type.Equals("Export", StringComparison.OrdinalIgnoreCase) || type == "2")
                {
                    quantity = -Math.Abs(quantity);
                }
                
                return new InventoryTransactionResponse
                {
                    TransactionId = t.TransactionId,
                    VariantId = t.VariantId ?? 0,
                    ProductName = t.Variant?.Product?.ProductName ?? string.Empty,
                    Sku = t.Variant?.Sku ?? string.Empty,
                    VariantLabel = $"{t.Variant?.Size?.SizeName ?? ""} {t.Variant?.Color?.ColorName ?? ""}".Trim(),
                    Quantity = quantity,
                    Type = type,
                    Note = parsed.Notes,
                    Reason = parsed.Reason,
                    StaffName = t.StaffName,
                    CreatedAt = t.CreatedAt
                };
            }).ToList();
        }

        public async Task<List<ProductMinimalResponse>> GetProductsMinimalAsync()
        {
            var products = await _repo.GetProductsWithVariantsAsync();

            return products.Select(p => new ProductMinimalResponse
            {
                ProductId = p.ProductId,
                ProductName = p.ProductName ?? string.Empty,
                Variants = p.ProductVariants.Select(v => new VariantMinimalResponse
                {
                    VariantId = v.VariantId,
                    Sku = v.Sku ?? string.Empty,
                    Size = v.Size?.SizeName ?? string.Empty,
                    Color = v.Color?.ColorName ?? string.Empty
                }).ToList()
            }).ToList();
        }

        public async Task<InventoryTransactionResponse> CreateTransactionAsync(InventoryTransactionRequest request, int? staffUserId, string? fallbackStaffName)
        {
            var inventory = await _repo.GetByVariantIdAsync(request.VariantId);
            if (inventory == null)
                throw new Exception("Inventory not found for this variant");

            var persistedNote = BuildPersistedNote(request);
            var parsedNote = SplitNote(persistedNote);
            var staffName = await ResolveStaffNameAsync(staffUserId, fallbackStaffName);

            // Update inventory quantity
            if (request.Type == InventoryTransactionType.Export)
            {
                if ((inventory.Quantity ?? 0) < request.Quantity)
                    throw new Exception("Insufficient inventory quantity for this transaction");

                inventory.Quantity = (inventory.Quantity ?? 0) - request.Quantity;
            }
            else if (request.Type == InventoryTransactionType.Import)
            {
                inventory.Quantity = (inventory.Quantity ?? 0) + request.Quantity;
            }
            else if (request.Type == InventoryTransactionType.Adjustment)
            {
                inventory.Quantity = request.Quantity;
            }
            inventory.LastUpdated = DateTime.Now;

            // Create transaction record
            var transaction = new InventoryTransaction
            {
                VariantId = request.VariantId,
                Quantity = request.Quantity,
                StaffName = NormalizeStaffName(staffName),
                Type = request.Type.ToString(),
                Note = persistedNote,
                CreatedAt = DateTime.Now
            };

            await _repo.AddTransactionAsync(transaction);
            await _repo.SaveChangesAsync();

            var responseQuantity = request.Quantity;
            if (request.Type == InventoryTransactionType.Export)
            {
                responseQuantity = -responseQuantity;
            }

            return new InventoryTransactionResponse
            {
                TransactionId = transaction.TransactionId,
                VariantId = transaction.VariantId ?? 0,
                ProductName = inventory.Variant?.Product?.ProductName ?? string.Empty,
                Sku = inventory.Variant?.Sku ?? string.Empty,
                VariantLabel = $"{inventory.Variant?.Size?.SizeName ?? ""} {inventory.Variant?.Color?.ColorName ?? ""}".Trim(),
                Quantity = responseQuantity,
                Type = transaction.Type ?? string.Empty,
                Note = parsedNote.Notes,
                Reason = parsedNote.Reason,
                StaffName = transaction.StaffName,
                CreatedAt = transaction.CreatedAt
            };
        }

        public List<string> GetReasons(InventoryTransactionType? type)
        {
            if (type == null) return new List<string>();
            
            return type switch
            {
                InventoryTransactionType.Import => new List<string> 
                { 
                    "Nhập hàng mới từ NCC",
                    "Nhập trả lại từ khách hàng",
                    "Nhập điều chuyển từ chi nhánh khác",
                    "Nhập bù điều chỉnh" 
                },
                InventoryTransactionType.Export => new List<string>
                {
                    "Xuất trả nhà cung cấp",
                    "Xuất điều chuyển chi nhánh",
                    "Xuất hàng mẫu",
                    "Xuất sử dụng nội bộ"
                },
                InventoryTransactionType.Adjustment => new List<string>
                {
                    "Kiểm kê thừa",
                    "Kiểm kê thiếu",
                    "Điều chỉnh sau kiểm kê",
                    "Điều chỉnh hàng lỗi/hư hỏng",
                    "Điều chỉnh hết hạn",
                    "Điều chỉnh khác"
                },
                _ => new List<string>()
            };
        }

        public Dictionary<string, List<string>> GetAllReasonsByType()
        {
            var result = new Dictionary<string, List<string>>();
            
            foreach (InventoryTransactionType type in Enum.GetValues(typeof(InventoryTransactionType)))
            {
                result[type.ToString()] = GetReasons(type);
            }
            
            return result;
        }

        private static (string Reason, string? Notes) SplitNote(string? note)
        {
            if (string.IsNullOrWhiteSpace(note))
                return (string.Empty, string.Empty);

            var normalized = note.Replace("\r\n", "\n");
            var parts = normalized.Split(new[] { '\n' }, 2, StringSplitOptions.None);
            var reason = parts[0].Trim();
            var notes = parts.Length > 1 ? parts[1].Trim() : string.Empty;
            return (reason, notes);
        }

        private static string BuildPersistedNote(InventoryTransactionRequest request)
        {
            var reason = (request.Reason ?? string.Empty).Trim();
            var notes = (request.Notes ?? request.Note ?? string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(notes))
                return reason.Length <= 500 ? reason : reason[..500];

            var combined = $"{reason}\n{notes}";
            if (combined.Length <= 500)
                return combined;

            var maxNotesLength = Math.Max(0, 500 - reason.Length - 1);
            var trimmedNotes = maxNotesLength > 0 ? notes[..Math.Min(notes.Length, maxNotesLength)] : string.Empty;
            return trimmedNotes.Length > 0 ? $"{reason}\n{trimmedNotes}" : reason[..Math.Min(reason.Length, 500)];
        }

        private static string NormalizeStaffName(string? staffName)
        {
            var normalized = (staffName ?? string.Empty).Trim();
            if (normalized.Length == 0)
                return "Unknown";

            return normalized.Length <= 255 ? normalized : normalized[..255];
        }

        private async Task<string> ResolveStaffNameAsync(int? staffUserId, string? fallbackStaffName)
        {
            if (staffUserId.HasValue)
            {
                var user = await _userRepo.GetByIdAsync(staffUserId.Value);
                if (!string.IsNullOrWhiteSpace(user?.FullName))
                    return NormalizeStaffName(user.FullName);
            }

            return NormalizeStaffName(fallbackStaffName);
        }
    }
}
