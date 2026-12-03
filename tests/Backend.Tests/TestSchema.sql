-- Copy of the hand-made schema in test.db (without the AI tables, which
-- AiSchemaInitializer adds). Refresh it if test.db's tables change.
CREATE TABLE Users (
    user_id INTEGER PRIMARY KEY AUTOINCREMENT,
    first_name TEXT NOT NULL,
    last_name TEXT NOT NULL,
    username TEXT NOT NULL UNIQUE,
    email TEXT NOT NULL UNIQUE,
    date_created TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
CREATE TABLE Passwords (
    user_id INTEGER PRIMARY KEY,
    password_hash TEXT NOT NULL,
    date_created TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,

    FOREIGN KEY (user_id)
        REFERENCES Users(user_id)
        ON DELETE CASCADE
);
CREATE TABLE Transactions (
    transaction_id INTEGER PRIMARY KEY AUTOINCREMENT,
    user_id INTEGER NOT NULL,
    date TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
    amount_cents INTEGER NOT NULL CHECK (amount_cents > 0),

    FOREIGN KEY (user_id)
        REFERENCES Users(user_id)
        ON DELETE CASCADE
);
CREATE TABLE User_Expenses (
    expense_id INTEGER PRIMARY KEY AUTOINCREMENT,
    user_id INTEGER NOT NULL,
    amount_monthly_cents INTEGER NOT NULL
        CHECK (amount_monthly_cents >= 0),
    name TEXT NOT NULL,

    FOREIGN KEY (user_id)
        REFERENCES Users(user_id)
        ON DELETE CASCADE
);
CREATE TABLE User_Income (
    income_id INTEGER PRIMARY KEY AUTOINCREMENT,
    user_id INTEGER NOT NULL,
    amount_monthly_cents INTEGER NOT NULL
        CHECK (amount_monthly_cents >= 0),
    name TEXT NOT NULL,

    FOREIGN KEY (user_id)
        REFERENCES Users(user_id)
        ON DELETE CASCADE
);
CREATE TABLE Wishlists (
    wishlist_id INTEGER PRIMARY KEY AUTOINCREMENT,
    user_id INTEGER NOT NULL,
    name TEXT NOT NULL,

    FOREIGN KEY (user_id)
        REFERENCES Users(user_id)
        ON DELETE CASCADE
);
CREATE TABLE Wishlist_Items (
    wishlist_item_id INTEGER PRIMARY KEY AUTOINCREMENT,
    wishlist_id INTEGER NOT NULL,
    name TEXT NOT NULL,
    link TEXT NOT NULL,

    CHECK (
        link LIKE 'https://%' OR
        link LIKE 'http://%'
    ),

    FOREIGN KEY (wishlist_id)
        REFERENCES Wishlists(wishlist_id)
        ON DELETE CASCADE
);
CREATE TABLE Emergency_Funds (
    emergency_fund_id INTEGER PRIMARY KEY AUTOINCREMENT,
    user_id INTEGER NOT NULL,
    amount_cents INTEGER NOT NULL DEFAULT 0
        CHECK (amount_cents >= 0),
    goal_number_cents INTEGER NOT NULL
        CHECK (goal_number_cents > 0),

    FOREIGN KEY (user_id)
        REFERENCES Users(user_id)
        ON DELETE CASCADE,

    UNIQUE (user_id)
);
CREATE TABLE Monthly_Goals (
    monthly_goal_id INTEGER PRIMARY KEY AUTOINCREMENT,
    user_id INTEGER NOT NULL,
    amount_cents INTEGER NOT NULL
        CHECK (amount_cents > 0),

    FOREIGN KEY (user_id)
        REFERENCES Users(user_id)
        ON DELETE CASCADE
);
CREATE TABLE AI_Chats (
    message_id INTEGER PRIMARY KEY AUTOINCREMENT,
    user_id INTEGER NOT NULL,
    message TEXT NOT NULL,
    date_created TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,

    FOREIGN KEY (user_id)
        REFERENCES Users(user_id)
        ON DELETE CASCADE
);
