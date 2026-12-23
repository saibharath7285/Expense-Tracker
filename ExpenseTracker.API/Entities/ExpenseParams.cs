using System.ComponentModel.DataAnnotations;

namespace ExpenseTracker.API.Entities;

public class AddExpense_Params : StoredProcedureParams
{
    [Required]
    [StringLength(150, MinimumLength = 1)]
    public string Title { get; set; } = string.Empty;

    [Range(1, int.MaxValue)]
    public int CategoryId { get; set; }

    [Range(1, int.MaxValue)]
    public int SubCategoryId { get; set; }

    [Range(0.01, 999999999.99)]
    public decimal Amount { get; set; }

    public DateTime ExpenseDate { get; set; }

    [StringLength(500)]
    public string? Notes { get; set; }
}

public class UpdateExpense_Params : StoredProcedureParams
{
    public int Id { get; set; }

    [Required]
    [StringLength(150, MinimumLength = 1)]
    public string Title { get; set; } = string.Empty;

    [Range(1, int.MaxValue)]
    public int CategoryId { get; set; }

    [Range(1, int.MaxValue)]
    public int SubCategoryId { get; set; }

    [Range(0.01, 999999999.99)]
    public decimal Amount { get; set; }

    public DateTime ExpenseDate { get; set; }

    [StringLength(500)]
    public string? Notes { get; set; }
}

public class DeleteExpense_Params : StoredProcedureParams
{
    [Range(1, int.MaxValue)]
    public int Id { get; set; }
}