namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterSourceShapeTests
{
    private sealed class ShapeContext : DbContext
    {
        public ShapeContext(
            DbContextOptions<ShapeContext> options,
            ShapeProfile profile
        ) : base(options)
        {
            Profile = profile;
        }

        internal ShapeProfile Profile { get; }
        internal long TenantId { get; set; } = 1;

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            switch (Profile)
            {
                case ShapeProfile.Converted:
                    ConfigureConverted(model);
                    break;
                case ShapeProfile.Tph:
                case ShapeProfile.Tpt:
                case ShapeProfile.Tpc:
                    ConfigureHierarchy(model);
                    break;
                case ShapeProfile.Split:
                case ShapeProfile.Owned:
                    ConfigureShared(model);
                    break;
                case ShapeProfile.Views:
                    ConfigureViews(model);
                    break;
                default:
                    throw new InvalidOperationException("The fixture profile is outside its declared model variants.");
            }
        }

        private void ConfigureConverted(
            ModelBuilder model
        )
        {
            var node = model.Entity<ConvertedNode>();
            node
                .ToTable("WriterConvertedNodes")
                .UseStorageEngine("InnoDB")
                .HasCharSet("ascii");

            node.HasKey(row => row.StorageId);
            node
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            node
                .Property(row => row.PublicId)
                .HasConversion<GuidToStringConverter>()
                .HasColumnType("char(36)")
                .HasMaxLength(36)
                .IsFixedLength()
                .IsUnicode(false)
                .UseCollation("ascii_bin")
                .ValueGeneratedNever();

            node
                .Property(row => row.Payload)
                .HasMaxLength(512);

            node.HasAlternateKey(row => new
            {
                row.TenantId,
                row.GraphId,
                row.StorageId,
            });

            node
                .HasIndex(row => new
                {
                    row.TenantId,
                    row.GraphId,
                    row.PublicId,
                })
                .IsUnique();

            node.HasQueryFilter("Tenant", row => row.TenantId == TenantId);
            node.HasQueryFilter("SoftDelete", row => !row.Deleted);
            var edge = model.Entity<ConvertedEdge>();

            edge
                .ToTable("WriterConvertedEdges")
                .UseStorageEngine("InnoDB");

            edge.HasKey(row => row.StorageId);
            edge
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            edge
                .HasOne<ConvertedNode>()
                .WithMany()
                .HasForeignKey(row => new
                {
                    row.TenantId,
                    row.GraphId,
                    row.FromStorageId,
                })
                .HasPrincipalKey(row => new
                {
                    row.TenantId,
                    row.GraphId,
                    row.StorageId,
                })
                .OnDelete(DeleteBehavior.Restrict);

            edge
                .HasOne<ConvertedNode>()
                .WithMany()
                .HasForeignKey(row => new
                {
                    row.TenantId,
                    row.GraphId,
                    row.ToStorageId,
                })
                .HasPrincipalKey(row => new
                {
                    row.TenantId,
                    row.GraphId,
                    row.StorageId,
                })
                .OnDelete(DeleteBehavior.Restrict);
        }

        private void ConfigureHierarchy(
            ModelBuilder model
        )
        {
            var root = model.Entity<HierarchyNode>();

            root.HasKey(row => row.StorageId);
            root
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            root
                .Property(row => row.PublicId)
                .ValueGeneratedNever();

            root
                .Property(row => row.Payload)
                .HasMaxLength(512);

            root.HasQueryFilter("Tenant", row => row.TenantId == TenantId);
            root.HasQueryFilter("SoftDelete", row => !row.Deleted);
            model
                .Entity<MemberNode>()
                .Property(row => row.MemberNote)
                .HasMaxLength(512);

            model
                .Entity<OtherNode>()
                .Property(row => row.OtherNote)
                .HasMaxLength(512);

            if (Profile is ShapeProfile.Tph)
            {
                root
                    .UseTphMappingStrategy()
                    .ToTable("WriterHierarchyRows")
                    .UseStorageEngine("InnoDB");

                root
                    .HasDiscriminator<string>("Kind")
                    .HasValue<HierarchyNode>("base")
                    .HasValue<MemberNode>("member")
                    .HasValue<OtherNode>("other");

                root
                    .Property<string>("Kind")
                    .HasMaxLength(16);
            }
            else
            {
                if (Profile is ShapeProfile.Tpt)
                {
                    root.UseTptMappingStrategy();
                }
                else
                {
                    root.UseTpcMappingStrategy();
                }

                root
                    .ToTable("WriterHierarchyBase")
                    .UseStorageEngine("InnoDB");

                model
                    .Entity<MemberNode>()
                    .ToTable("WriterHierarchyMembers")
                    .UseStorageEngine("InnoDB");

                model
                    .Entity<OtherNode>()
                    .ToTable("WriterHierarchyOthers")
                    .UseStorageEngine("InnoDB");
            }
        }

        private void ConfigureShared(
            ModelBuilder model
        )
        {
            var root = model.Entity<SharedOwner>();

            root
                .ToTable(
                    Profile is ShapeProfile.Owned
                        ? "WriterOwnedOwners"
                        : "WriterSplitRows")
                .UseStorageEngine("InnoDB");

            root.HasKey(row => row.StorageId);
            root
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            root
                .Property(row => row.PublicId)
                .ValueGeneratedNever();

            root
                .Property(row => row.Payload)
                .HasMaxLength(512);

            root.HasQueryFilter("Tenant", row => row.TenantId == TenantId);
            root.HasQueryFilter("SoftDelete", row => !row.Deleted);

            if (Profile is ShapeProfile.Owned)
            {
                root.OwnsOne(
                    row => row.Detail,
                    detail =>
                    {
                        detail.ToTable("WriterOwnedDetails");
                        detail
                            .WithOwner()
                            .HasForeignKey(row => row.StorageId);

                        detail.HasKey(row => row.StorageId);
                        detail
                            .Property(row => row.StorageId)
                            .ValueGeneratedNever();

                        detail
                            .Property(row => row.Enabled)
                            .HasColumnName("DetailEnabled");

                        detail
                            .Property(row => row.Version)
                            .HasColumnName("DetailVersion");

                        detail
                            .Property(row => row.Payload)
                            .HasColumnName("DetailPayload")
                            .HasMaxLength(512);
                    });
            }
            else
            {
                var detail = model.Entity<SharedDetail>();

                detail
                    .ToTable("WriterSplitRows")
                    .UseStorageEngine("InnoDB");

                detail.HasKey(row => row.StorageId);
                detail
                    .Property(row => row.StorageId)
                    .ValueGeneratedNever();

                detail
                    .Property(row => row.Enabled)
                    .HasColumnName("DetailEnabled");

                detail
                    .Property(row => row.Version)
                    .HasColumnName("DetailVersion");

                detail
                    .Property(row => row.Payload)
                    .HasColumnName("DetailPayload")
                    .HasMaxLength(512);

                root
                    .HasOne(row => row.Detail)
                    .WithOne()
                    .HasForeignKey<SharedDetail>(row => row.StorageId);
            }

            root
                .Navigation(row => row.Detail)
                .IsRequired();
        }

        private void ConfigureViews(
            ModelBuilder model
        )
        {
            foreach (var algorithm in new[] { "Physical", "MERGE", "TEMPTABLE", "UNDEFINED" })
            {
                var row = model.SharedTypeEntity<ViewRow>(ViewEntityName(algorithm));

                if (algorithm == "Physical")
                {
                    row.ToTable("WriterNodes");
                }
                else
                {
                    row.ToView("WriterShape" + algorithm);
                }

                row.HasKey(value => value.StorageId);
                row
                    .Property(value => value.StorageId)
                    .ValueGeneratedNever();

                row
                    .Property(value => value.PublicId)
                    .ValueGeneratedNever();

                row
                    .Property(value => value.Payload)
                    .HasMaxLength(512);

                row.HasQueryFilter("Tenant", value => value.TenantId == TenantId);
                row.HasQueryFilter("SoftDelete", value => !value.Deleted);
            }
        }
    }
}
