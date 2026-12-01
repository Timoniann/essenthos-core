SELECT c.table_name, c.column_name, cl.reltuples::bigint FROM information_schema.columns c JOIN pg_class cl ON cl.relname=c.table_name AND cl.relkind='r'
WHERE c.table_schema='public' AND c.data_type IN ('text','character varying') AND cl.reltuples BETWEEN 0 AND 600000 ORDER BY 1,2;
