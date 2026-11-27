-- データソース Main (SQLite) の表: ログインするユーザーと一時ファイル。desknet's NEO のデータはここに置かない
-- 初期ユーザー: admin / admin
-- taro は desknet's NEO のアカウント (モックのユーザー yamada) でだけ入れるユーザー (パスワードを持たない。desknets_user_id が desknet's NEO のユーザー ID = ユーザーシステム ID)
CREATE TABLE app_users (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    user_name TEXT NOT NULL UNIQUE,
    name TEXT,
    email TEXT,
    desknets_user_id TEXT UNIQUE,
    hash TEXT NOT NULL,
    salt TEXT NOT NULL,
    session_stamp TEXT
);

CREATE TABLE temporary_files (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    guid TEXT NOT NULL,
    created_date_time TEXT NULL
);

INSERT INTO app_users (id, user_name, name, email, desknets_user_id, hash, salt) VALUES
(1, 'admin', '管理者', NULL, NULL, 'pUNVPHEWYngAim7aUFjf6kWtIROxrpzJPprcipyPujw=', 'CPYn8K+ecURogSHP5KTZ04lEbiAjZoq9wvwk5aIAQQg='),
(2, 'taro', '山田 太郎', 'taro.yamada@example.com', '2', '', '');
