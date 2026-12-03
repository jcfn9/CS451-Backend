using Backend.Models;
using Microsoft.EntityFrameworkCore;

namespace Backend.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public DbSet<User> Users => Set<User>();
    public DbSet<Password> Passwords => Set<Password>();
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<UserExpense> UserExpenses => Set<UserExpense>();
    public DbSet<UserIncome> UserIncome => Set<UserIncome>();
    public DbSet<MonthlyGoal> MonthlyGoals => Set<MonthlyGoal>();
    public DbSet<EmergencyFund> EmergencyFunds => Set<EmergencyFund>();
    public DbSet<Wishlist> Wishlists => Set<Wishlist>();
    public DbSet<WishlistItem> WishlistItems => Set<WishlistItem>();
    public DbSet<AIChat> AIChats => Set<AIChat>();
    public DbSet<AiConversation> AiConversations => Set<AiConversation>();
    public DbSet<AiMessage> AiMessages => Set<AiMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // AI assistant tables (created by AiSchemaInitializer).
        modelBuilder.Entity<AiConversation>(entity =>
        {
            entity.ToTable("AI_Conversations");
            entity.HasKey(e => e.ConversationId);
            entity.Property(e => e.ConversationId).HasColumnName("conversation_id");
            entity.Property(e => e.UserId).HasColumnName("user_id");
            entity.Property(e => e.Title).HasColumnName("title");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            entity.Property(e => e.HistorySummary).HasColumnName("history_summary");
            entity.Property(e => e.SummarizedThroughMessageId).HasColumnName("summarized_through_message_id");
            entity.HasMany(e => e.Messages)
                .WithOne(m => m.Conversation)
                .HasForeignKey(m => m.ConversationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AiMessage>(entity =>
        {
            entity.ToTable("AI_Messages");
            entity.HasKey(e => e.MessageId);
            entity.Property(e => e.MessageId).HasColumnName("message_id");
            entity.Property(e => e.ConversationId).HasColumnName("conversation_id");
            entity.Property(e => e.Role).HasColumnName("role");
            entity.Property(e => e.Content).HasColumnName("content");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.TokenCount).HasColumnName("token_count");
        });

        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTable("Users");
            entity.HasKey(e => e.UserId);
            entity.Property(e => e.UserId).HasColumnName("user_id");
            entity.Property(e => e.FirstName).HasColumnName("first_name");
            entity.Property(e => e.LastName).HasColumnName("last_name");
            entity.Property(e => e.Username).HasColumnName("username");
            entity.Property(e => e.Email).HasColumnName("email");
            entity.Property(e => e.DateCreated).HasColumnName("date_created");
        });

        modelBuilder.Entity<Password>(entity =>
        {
            entity.ToTable("Passwords");
            entity.HasKey(e => e.UserId);
            entity.Property(e => e.UserId)
                .HasColumnName("user_id")
                .ValueGeneratedNever();
            entity.Property(e => e.PasswordHash).HasColumnName("password_hash");
            entity.Property(e => e.DateCreated).HasColumnName("date_created");
        });

        modelBuilder.Entity<Transaction>(entity =>
        {
            entity.ToTable("Transactions");
            entity.HasKey(e => e.TransactionId);
            entity.Property(e => e.TransactionId).HasColumnName("transaction_id");
            entity.Property(e => e.UserId).HasColumnName("user_id");
            entity.Property(e => e.Date).HasColumnName("date");
            entity.Property(e => e.AmountCents).HasColumnName("amount_cents");
        });

        modelBuilder.Entity<UserExpense>(entity =>
        {
            entity.ToTable("User_Expenses");
            entity.HasKey(e => e.ExpenseId);
            entity.Property(e => e.ExpenseId).HasColumnName("expense_id");
            entity.Property(e => e.UserId).HasColumnName("user_id");
            entity.Property(e => e.AmountMonthlyCents)
                .HasColumnName("amount_monthly_cents");
            entity.Property(e => e.Name).HasColumnName("name");
        });

        modelBuilder.Entity<UserIncome>(entity =>
        {
            entity.ToTable("User_Income");
            entity.HasKey(e => e.IncomeId);
            entity.Property(e => e.IncomeId).HasColumnName("income_id");
            entity.Property(e => e.UserId).HasColumnName("user_id");
            entity.Property(e => e.AmountMonthlyCents)
                .HasColumnName("amount_monthly_cents");
            entity.Property(e => e.Name).HasColumnName("name");
        });

        modelBuilder.Entity<MonthlyGoal>(entity =>
        {
            entity.ToTable("Monthly_Goals");
            entity.HasKey(e => e.MonthlyGoalId);
            entity.Property(e => e.MonthlyGoalId).HasColumnName("monthly_goal_id");
            entity.Property(e => e.UserId).HasColumnName("user_id");
            entity.Property(e => e.AmountCents).HasColumnName("amount_cents");
        });

        modelBuilder.Entity<EmergencyFund>(entity =>
        {
            entity.ToTable("Emergency_Funds");
            entity.HasKey(e => e.EmergencyFundId);
            entity.Property(e => e.EmergencyFundId).HasColumnName("emergency_fund_id");
            entity.Property(e => e.UserId).HasColumnName("user_id");
            entity.Property(e => e.AmountCents).HasColumnName("amount_cents");
            entity.Property(e => e.GoalNumberCents)
                .HasColumnName("goal_number_cents");
        });

        modelBuilder.Entity<Wishlist>(entity =>
        {
            entity.ToTable("Wishlists");
            entity.HasKey(e => e.WishlistId);
            entity.Property(e => e.WishlistId).HasColumnName("wishlist_id");
            entity.Property(e => e.UserId).HasColumnName("user_id");
            entity.Property(e => e.Name).HasColumnName("name");
        });

        modelBuilder.Entity<WishlistItem>(entity =>
        {
            entity.ToTable("Wishlist_Items");
            entity.HasKey(e => e.WishlistItemId);
            entity.Property(e => e.WishlistItemId).HasColumnName("wishlist_item_id");
            entity.Property(e => e.WishlistId).HasColumnName("wishlist_id");
            entity.Property(e => e.Name).HasColumnName("name");
            entity.Property(e => e.Link).HasColumnName("link");
        });

        modelBuilder.Entity<AIChat>(entity =>
        {
            entity.ToTable("AI_Chats");
            entity.HasKey(e => e.MessageId);
            entity.Property(e => e.MessageId).HasColumnName("message_id");
            entity.Property(e => e.UserId).HasColumnName("user_id");
            entity.Property(e => e.Message).HasColumnName("message");
            entity.Property(e => e.DateCreated).HasColumnName("date_created");
        });
    }
}