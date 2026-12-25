using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dracocephalum.Nightingale.Server.Polecat.Data.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "nightingale");

            migrationBuilder.CreateTable(
                name: "Lease",
                schema: "nightingale",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Owner = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    OwnerAddress = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Lease", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OrdinalLink",
                schema: "nightingale",
                columns: table => new
                {
                    Type = table.Column<byte>(type: "tinyint", nullable: false),
                    TenantId = table.Column<string>(type: "varchar(250)", unicode: false, maxLength: 250, nullable: false),
                    Key = table.Column<string>(type: "varchar(500)", unicode: false, maxLength: 500, nullable: false),
                    Ordinal = table.Column<long>(type: "bigint", nullable: false),
                    SeqId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrdinalLink", x => new { x.Type, x.TenantId, x.Key, x.Ordinal });
                });

            migrationBuilder.CreateTable(
                name: "OrdinalSequencingProgress",
                schema: "nightingale",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "varchar(250)", unicode: false, maxLength: 250, nullable: true),
                    Position = table.Column<long>(type: "bigint", nullable: false),
                    Fault = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    FaultedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrdinalSequencingProgress", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PersistentSubscription",
                schema: "nightingale",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "varchar(250)", unicode: false, maxLength: 250, nullable: false),
                    Stream = table.Column<string>(type: "varchar(250)", unicode: false, maxLength: 250, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    StartPosition = table.Column<long>(type: "bigint", nullable: true),
                    MessageTimeoutMs = table.Column<long>(type: "bigint", nullable: false),
                    MaxRetryCount = table.Column<int>(type: "int", nullable: false),
                    CheckpointUpperBound = table.Column<int>(type: "int", nullable: false),
                    CheckpointAfterMs = table.Column<long>(type: "bigint", nullable: false),
                    CheckpointLowerBound = table.Column<int>(type: "int", nullable: false),
                    BufferSize = table.Column<int>(type: "int", nullable: false),
                    MaxSubscriberCount = table.Column<int>(type: "int", nullable: false),
                    PositionKind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ConsumerStrategy = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Filter = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CheckpointPosition = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LiveSnapshotAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LiveConnectedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LiveConsumerCount = table.Column<int>(type: "int", nullable: true),
                    LiveConsumerAddress = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    LiveConsumerBufferSize = table.Column<int>(type: "int", nullable: true),
                    LiveInFlightCount = table.Column<int>(type: "int", nullable: true),
                    LiveAwaitingRetryCount = table.Column<int>(type: "int", nullable: true),
                    LiveCheckpointPosition = table.Column<long>(type: "bigint", nullable: true),
                    LiveOldestInFlightAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PersistentSubscription", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SequenceHead",
                schema: "nightingale",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "varchar(250)", unicode: false, maxLength: 250, nullable: true),
                    Position = table.Column<long>(type: "bigint", nullable: false),
                    CheckedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SequenceHead", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StoreProperty",
                schema: "nightingale",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Value = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StoreProperty", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Tenant",
                schema: "nightingale",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    StoreTenantId = table.Column<string>(type: "varchar(250)", unicode: false, maxLength: 250, nullable: false),
                    IsDisabled = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Tenant", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SubscriptionOutboxEntry",
                schema: "nightingale",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PersistentSubscriptionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Position = table.Column<long>(type: "bigint", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    Ordinal = table.Column<long>(type: "bigint", nullable: true),
                    EventId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    DueAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    QueuedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubscriptionOutboxEntry", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SubscriptionOutboxEntry_PersistentSubscription_PersistentSubscriptionId",
                        column: x => x.PersistentSubscriptionId,
                        principalSchema: "nightingale",
                        principalTable: "PersistentSubscription",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SubscriptionParkedEvent",
                schema: "nightingale",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PersistentSubscriptionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Position = table.Column<long>(type: "bigint", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    Ordinal = table.Column<long>(type: "bigint", nullable: true),
                    EventId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    ParkedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubscriptionParkedEvent", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SubscriptionParkedEvent_PersistentSubscription_PersistentSubscriptionId",
                        column: x => x.PersistentSubscriptionId,
                        principalSchema: "nightingale",
                        principalTable: "PersistentSubscription",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Credential",
                schema: "nightingale",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    PasswordHash = table.Column<string>(type: "varchar(500)", unicode: false, maxLength: 500, nullable: false),
                    Role = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsDisabled = table.Column<bool>(type: "bit", nullable: false),
                    SecurityStamp = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FailedAttempts = table.Column<int>(type: "int", nullable: false),
                    LockedUntil = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    PasswordChangedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Credential", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Credential_Tenant_TenantId",
                        column: x => x.TenantId,
                        principalSchema: "nightingale",
                        principalTable: "Tenant",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Credential_Name",
                schema: "nightingale",
                table: "Credential",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Credential_TenantId",
                schema: "nightingale",
                table: "Credential",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_Lease_Name",
                schema: "nightingale",
                table: "Lease",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrdinalLink_Type_TenantId_SeqId",
                schema: "nightingale",
                table: "OrdinalLink",
                columns: new[] { "Type", "TenantId", "SeqId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrdinalSequencingProgress_TenantId",
                schema: "nightingale",
                table: "OrdinalSequencingProgress",
                column: "TenantId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PersistentSubscription_TenantId_Stream_Name",
                schema: "nightingale",
                table: "PersistentSubscription",
                columns: new[] { "TenantId", "Stream", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SequenceHead_TenantId",
                schema: "nightingale",
                table: "SequenceHead",
                column: "TenantId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StoreProperty_Name",
                schema: "nightingale",
                table: "StoreProperty",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionOutboxEntry_PersistentSubscriptionId_Position",
                schema: "nightingale",
                table: "SubscriptionOutboxEntry",
                columns: new[] { "PersistentSubscriptionId", "Position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionParkedEvent_PersistentSubscriptionId_Position",
                schema: "nightingale",
                table: "SubscriptionParkedEvent",
                columns: new[] { "PersistentSubscriptionId", "Position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Tenant_Name",
                schema: "nightingale",
                table: "Tenant",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Tenant_StoreTenantId",
                schema: "nightingale",
                table: "Tenant",
                column: "StoreTenantId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Credential",
                schema: "nightingale");

            migrationBuilder.DropTable(
                name: "Lease",
                schema: "nightingale");

            migrationBuilder.DropTable(
                name: "OrdinalLink",
                schema: "nightingale");

            migrationBuilder.DropTable(
                name: "OrdinalSequencingProgress",
                schema: "nightingale");

            migrationBuilder.DropTable(
                name: "SequenceHead",
                schema: "nightingale");

            migrationBuilder.DropTable(
                name: "StoreProperty",
                schema: "nightingale");

            migrationBuilder.DropTable(
                name: "SubscriptionOutboxEntry",
                schema: "nightingale");

            migrationBuilder.DropTable(
                name: "SubscriptionParkedEvent",
                schema: "nightingale");

            migrationBuilder.DropTable(
                name: "Tenant",
                schema: "nightingale");

            migrationBuilder.DropTable(
                name: "PersistentSubscription",
                schema: "nightingale");
        }
    }
}
