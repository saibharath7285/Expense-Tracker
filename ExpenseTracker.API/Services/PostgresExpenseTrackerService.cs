using System.Data;
using ExpenseTracker.API.Contracts;
using ExpenseTracker.API.Entities;
using ExpenseTracker.API.Entities.DBConstants;
using Npgsql;

namespace ExpenseTracker.API.Services;

public sealed class PostgresExpenseTrackerService : IExpenseTrackerService
{
    private readonly string _connectionString;

    public PostgresExpenseTrackerService(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("PostgresConnection")
            ?? configuration.GetConnectionString("AdventureWorksConnection")
            ?? throw new InvalidOperationException("PostgreSQL connection string is not configured.");
    }

    public async Task<List<Expense_Result>> GetExpensesAsync()
    {
        var results = new List<Expense_Result>();
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(PostgresFunctionConstants.GET_EXPENSES, conn)
        {
            CommandType = CommandType.StoredProcedure
        };
        await using var reader = await cmd.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            results.Add(new Expense_Result
            {
                Id = reader.GetInt32(0),
                Title = reader.GetString(1),
                CategoryId = reader.GetInt32(2),
                CategoryName = reader.GetString(3),
                SubCategoryId = reader.GetInt32(4),
                SubCategoryName = reader.GetString(5),
                Amount = reader.GetDecimal(6),
                ExpenseDate = reader.GetDateTime(7),
                Notes = reader.IsDBNull(8) ? null : reader.GetString(8),
                CreateDateTime = reader.IsDBNull(9) ? null : reader.GetDateTime(9)
            });
        }

        return results;
    }

    public async Task<List<GetCategories_Result>> GetCategoriesAsync()
    {
        var results = new List<GetCategories_Result>();
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(PostgresFunctionConstants.GET_CATEGORIES, conn)
        {
            CommandType = CommandType.StoredProcedure
        };
        await using var reader = await cmd.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            results.Add(new GetCategories_Result
            {
                CategoryId = reader.GetInt32(0),
                CategoryName = reader.GetString(1),
                SubCategoryId = reader.IsDBNull(2) ? null : reader.GetInt32(2),
                SubCategoryName = reader.IsDBNull(3) ? null : reader.GetString(3)
            });
        }

        return results;
    }

    public async Task<List<GetSpendingSummary_Result>> GetSpendingSummaryAsync()
    {
        var results = new List<GetSpendingSummary_Result>();
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(PostgresFunctionConstants.GET_SPENDING_SUMMARY, conn)
        {
            CommandType = CommandType.StoredProcedure
        };
        await using var reader = await cmd.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            results.Add(new GetSpendingSummary_Result
            {
                CategoryName = reader.GetString(0),
                ExpenseCount = reader.GetInt32(1),
                TotalAmount = reader.GetDecimal(2)
            });
        }

        return results;
    }

    public async Task<int> AddExpenseAsync(AddExpense_Params model)
    {
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(PostgresFunctionConstants.ADD_EXPENSE, conn)
        {
            CommandType = CommandType.StoredProcedure
        };
        cmd.Parameters.AddWithValue("p_title", model.Title);
        cmd.Parameters.AddWithValue("p_category_id", model.CategoryId);
        cmd.Parameters.AddWithValue("p_sub_category_id", model.SubCategoryId);
        cmd.Parameters.AddWithValue("p_amount", model.Amount);
        cmd.Parameters.AddWithValue("p_expense_date", model.ExpenseDate);
        cmd.Parameters.AddWithValue("p_notes", (object?)model.Notes ?? DBNull.Value);

        var result = await cmd.ExecuteScalarAsync();
        return Convert.ToInt32(result);
    }

    public async Task<bool> UpdateExpenseAsync(UpdateExpense_Params model)
    {
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(PostgresFunctionConstants.UPDATE_EXPENSE, conn)
        {
            CommandType = CommandType.StoredProcedure
        };
        cmd.Parameters.AddWithValue("p_id", model.Id);
        cmd.Parameters.AddWithValue("p_title", model.Title);
        cmd.Parameters.AddWithValue("p_category_id", model.CategoryId);
        cmd.Parameters.AddWithValue("p_sub_category_id", model.SubCategoryId);
        cmd.Parameters.AddWithValue("p_amount", model.Amount);
        cmd.Parameters.AddWithValue("p_expense_date", model.ExpenseDate);
        cmd.Parameters.AddWithValue("p_notes", (object?)model.Notes ?? DBNull.Value);

        var result = await cmd.ExecuteScalarAsync();
        return Convert.ToInt32(result) > 0;
    }

    public async Task<bool> DeleteExpenseAsync(DeleteExpense_Params model)
    {
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(PostgresFunctionConstants.DELETE_EXPENSE, conn)
        {
            CommandType = CommandType.StoredProcedure
        };
        cmd.Parameters.AddWithValue("p_id", model.Id);

        var result = await cmd.ExecuteScalarAsync();
        return Convert.ToInt32(result) > 0;
    }
}