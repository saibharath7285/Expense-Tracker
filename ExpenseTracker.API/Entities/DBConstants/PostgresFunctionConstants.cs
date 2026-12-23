namespace ExpenseTracker.API.Entities.DBConstants;

public static class PostgresFunctionConstants
{
    public const string GET_EXPENSES = "fn_get_expenses";
    public const string ADD_EXPENSE = "fn_add_expense";
    public const string UPDATE_EXPENSE = "fn_update_expense";
    public const string DELETE_EXPENSE = "fn_delete_expense";
    public const string GET_CATEGORIES = "fn_get_categories";
    public const string GET_SPENDING_SUMMARY = "fn_get_spending_summary";

    public const string GET_KNOWLEDGE_CHUNK_HASHES = "fn_get_knowledge_chunk_hashes";
    public const string INSERT_KNOWLEDGE_CHUNK = "fn_insert_knowledge_chunk";
    public const string DELETE_KNOWLEDGE_CHUNK_BY_HASH = "fn_delete_knowledge_chunk_by_hash";
    public const string SEARCH_KNOWLEDGE_CHUNKS = "fn_search_knowledge_chunks";
}