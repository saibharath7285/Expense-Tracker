-- 1. Enable pgvector extension (built-in & free on AWS RDS PostgreSQL)
CREATE EXTENSION IF NOT EXISTS vector;

-- 2. Expense tables
CREATE TABLE IF NOT EXISTS expense_categories (
    id INT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    name VARCHAR(150) NOT NULL UNIQUE
);

CREATE TABLE IF NOT EXISTS expense_sub_categories (
    id INT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    category_id INT NOT NULL REFERENCES expense_categories(id),
    name VARCHAR(150) NOT NULL,
    create_date_time TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_expense_sub_categories_category_name UNIQUE (category_id, name)
);

CREATE TABLE IF NOT EXISTS expenses (
    id INT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    title VARCHAR(150) NOT NULL,
    category_id INT NOT NULL REFERENCES expense_categories(id),
    sub_category_id INT NOT NULL REFERENCES expense_sub_categories(id),
    amount NUMERIC(18, 2) NOT NULL,
    expense_date TIMESTAMP NOT NULL,
    notes VARCHAR(500) NULL,
    create_date_time TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

-- 3. RAG Knowledge Chunks table (replaces SQL Server VECTOR(768))
CREATE TABLE IF NOT EXISTS knowledge_chunks (
    id INT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    source VARCHAR(260) NOT NULL,
    section VARCHAR(260) NOT NULL,
    content TEXT NOT NULL,
    content_hash CHAR(64) NOT NULL UNIQUE,
    embedding vector(768) NOT NULL,
    updated_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

-- 4. Seed Categories (idempotent)
INSERT INTO expense_categories (name) VALUES
    ('Food & Dining'),
    ('Travel & Transportation'),
    ('Utilities & Bills'),
    ('Office Supplies')
ON CONFLICT (name) DO NOTHING;

-- 5. Seed SubCategories (idempotent)
INSERT INTO expense_sub_categories (category_id, name)
SELECT c.id, v.name
FROM (VALUES
    ('Food & Dining', 'Pasta'),
    ('Food & Dining', 'Pizza'),
    ('Food & Dining', 'Chicken'),
    ('Food & Dining', 'Dal'),
    ('Travel & Transportation', 'Flight'),
    ('Travel & Transportation', 'Train'),
    ('Travel & Transportation', 'Taxi / Cab'),
    ('Travel & Transportation', 'Ship'),
    ('Utilities & Bills', 'Electricity'),
    ('Utilities & Bills', 'Water'),
    ('Utilities & Bills', 'Internet'),
    ('Utilities & Bills', 'Mobile Phone'),
    ('Office Supplies', 'Stationery'),
    ('Office Supplies', 'Software Subscription'),
    ('Office Supplies', 'Hardware / Peripherals')
) AS v(category_name, name)
JOIN expense_categories c ON c.name = v.category_name
ON CONFLICT (category_id, name) DO NOTHING;

-- 6. Expense Functions (replaces SQL Server Stored Procedures)
CREATE OR REPLACE FUNCTION fn_get_expenses()
RETURNS TABLE (
    id INT,
    title VARCHAR,
    category_id INT,
    category_name VARCHAR,
    sub_category_id INT,
    sub_category_name VARCHAR,
    amount NUMERIC,
    expense_date TIMESTAMP,
    notes VARCHAR,
    create_date_time TIMESTAMPTZ
)
LANGUAGE sql
AS $$
    SELECT e.id, e.title, e.category_id, c.name,
           e.sub_category_id, sc.name,
           e.amount, e.expense_date, e.notes, e.create_date_time
    FROM expenses e
    INNER JOIN expense_categories c ON e.category_id = c.id
    INNER JOIN expense_sub_categories sc ON e.sub_category_id = sc.id
    ORDER BY e.expense_date DESC, e.id DESC;
$$;

CREATE OR REPLACE FUNCTION fn_get_categories()
RETURNS TABLE (
    category_id INT,
    category_name VARCHAR,
    sub_category_id INT,
    sub_category_name VARCHAR
)
LANGUAGE sql
AS $$
    SELECT c.id, c.name, s.id, s.name
    FROM expense_categories c
    LEFT JOIN expense_sub_categories s ON c.id = s.category_id
    ORDER BY c.name, s.name;
$$;

CREATE OR REPLACE FUNCTION fn_get_spending_summary()
RETURNS TABLE (
    category_name VARCHAR,
    expense_count INT,
    total_amount NUMERIC
)
LANGUAGE sql
AS $$
    SELECT c.name,
           COUNT(e.id)::INT,
           COALESCE(SUM(e.amount), 0)
    FROM expense_categories c
    LEFT JOIN expenses e ON c.id = e.category_id
    GROUP BY c.name
    ORDER BY COALESCE(SUM(e.amount), 0) DESC;
$$;

CREATE OR REPLACE FUNCTION fn_add_expense(
    p_title VARCHAR,
    p_category_id INT,
    p_sub_category_id INT,
    p_amount NUMERIC,
    p_expense_date TIMESTAMP,
    p_notes VARCHAR DEFAULT NULL
)
RETURNS INT
LANGUAGE sql
AS $$
    INSERT INTO expenses (title, category_id, sub_category_id, amount, expense_date, notes, create_date_time)
    VALUES (p_title, p_category_id, p_sub_category_id, p_amount, p_expense_date, p_notes, NOW())
    RETURNING id;
$$;

CREATE OR REPLACE FUNCTION fn_update_expense(
    p_id INT,
    p_title VARCHAR,
    p_category_id INT,
    p_sub_category_id INT,
    p_amount NUMERIC,
    p_expense_date TIMESTAMP,
    p_notes VARCHAR DEFAULT NULL
)
RETURNS INT
LANGUAGE plpgsql
AS $$
DECLARE
    v_rows INT;
BEGIN
    UPDATE expenses
    SET title = p_title,
        category_id = p_category_id,
        sub_category_id = p_sub_category_id,
        amount = p_amount,
        expense_date = p_expense_date,
        notes = p_notes
    WHERE id = p_id;
    GET DIAGNOSTICS v_rows = ROW_COUNT;
    RETURN v_rows;
END;
$$;

CREATE OR REPLACE FUNCTION fn_delete_expense(p_id INT)
RETURNS INT
LANGUAGE plpgsql
AS $$
DECLARE
    v_rows INT;
BEGIN
    DELETE FROM expenses WHERE id = p_id;
    GET DIAGNOSTICS v_rows = ROW_COUNT;
    RETURN v_rows;
END;
$$;

-- 7. RAG Knowledge Functions (pgvector)
CREATE OR REPLACE FUNCTION fn_get_knowledge_chunk_hashes()
RETURNS TABLE (content_hash CHAR(64))
LANGUAGE sql
AS $$
    SELECT content_hash FROM knowledge_chunks;
$$;

CREATE OR REPLACE FUNCTION fn_delete_knowledge_chunk_by_hash(p_content_hash CHAR(64))
RETURNS VOID
LANGUAGE sql
AS $$
    DELETE FROM knowledge_chunks WHERE content_hash = p_content_hash;
$$;

CREATE OR REPLACE FUNCTION fn_insert_knowledge_chunk(
    p_source VARCHAR,
    p_section VARCHAR,
    p_content TEXT,
    p_content_hash CHAR(64),
    p_embedding_json TEXT
)
RETURNS VOID
LANGUAGE sql
AS $$
    INSERT INTO knowledge_chunks (source, section, content, content_hash, embedding, updated_at_utc)
    VALUES (p_source, p_section, p_content, p_content_hash, p_embedding_json::vector, NOW())
    ON CONFLICT (content_hash) DO NOTHING;
$$;

CREATE OR REPLACE FUNCTION fn_search_knowledge_chunks(
    p_query_embedding_json TEXT,
    p_limit INT DEFAULT 5,
    p_min_similarity DOUBLE PRECISION DEFAULT 0.3
)
RETURNS TABLE (
    source VARCHAR,
    section VARCHAR,
    content TEXT,
    similarity DOUBLE PRECISION
)
LANGUAGE sql
AS $$
    SELECT kc.source,
           kc.section,
           kc.content,
           (1.0 - (kc.embedding <=> p_query_embedding_json::vector))::DOUBLE PRECISION AS similarity
    FROM knowledge_chunks kc
    WHERE (1.0 - (kc.embedding <=> p_query_embedding_json::vector)) >= p_min_similarity
    ORDER BY kc.embedding <=> p_query_embedding_json::vector ASC
    LIMIT p_limit;
$$;