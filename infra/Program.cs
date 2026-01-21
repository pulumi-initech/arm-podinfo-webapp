using System.Collections.Generic;
using Pulumi;
using Pulumi.AzureNative.DocumentDB;
using Pulumi.AzureNative.DocumentDB.Inputs;
using Pulumi.AzureNative.Insights;
using Pulumi.AzureNative.Web;
using Pulumi.AzureNative.Web.Inputs;

// Aliases to resolve ambiguity between DocumentDB and Web namespaces
using DocumentDBCapabilityArgs = Pulumi.AzureNative.DocumentDB.Inputs.CapabilityArgs;
using DocumentDBManagedServiceIdentityArgs = Pulumi.AzureNative.DocumentDB.Inputs.ManagedServiceIdentityArgs;

return await Deployment.RunAsync(() =>
{
    var config = new Config();
    
    // Configuration values (matching ARM template parameters)
    var appName = config.Require("appName");
    var location = config.Get("location") ?? "eastus";
    var appServicePlanSku = config.Get("appServicePlanSku") ?? "P1v2";
    var appServicePlanCapacity = config.GetInt32("appServicePlanCapacity") ?? 2;
    var cosmosDbAccountName = config.Require("cosmosDbAccountName");
    var cosmosDbDatabaseName = config.Get("cosmosDbDatabaseName") ?? "appdb";
    var cosmosDbContainerName = config.Get("cosmosDbContainerName") ?? "items";
    var containerImage = config.Get("containerImage") ?? "stefanprodan/podinfo:latest";
    var containerPort = config.GetInt32("containerPort") ?? 9898;
    var resourceGroupName = config.Require("resourceGroupName");
    var subscriptionId = config.Require("subscriptionId");
    
    // Derived names (matching ARM template variables)
    var appServicePlanName = $"{appName}-plan";
    var applicationInsightsName = $"{appName}-insights";
    
    // Log Analytics workspace for Application Insights (auto-created by Azure)
    var workspaceResourceId = $"/subscriptions/{subscriptionId}/resourceGroups/ai_{applicationInsightsName}_47a2489a-e91f-4077-8fe9-f03fe85f20cb_managed/providers/Microsoft.OperationalInsights/workspaces/managed-{applicationInsightsName}-ws";

    // ============================================================
    // Cosmos DB Account
    // ============================================================
    var cosmosDbAccount = new DatabaseAccount("cosmosDbAccount", new DatabaseAccountArgs
    {
        AccountName = cosmosDbAccountName,
        ResourceGroupName = resourceGroupName,
        Location = location,
        Kind = DatabaseAccountKind.GlobalDocumentDB,
        DatabaseAccountOfferType = DatabaseAccountOfferType.Standard,
        ConsistencyPolicy = new ConsistencyPolicyArgs
        {
            DefaultConsistencyLevel = DefaultConsistencyLevel.Session,
            MaxIntervalInSeconds = 5,
            MaxStalenessPrefix = 100,
        },
        Locations = new[]
        {
            new LocationArgs
            {
                LocationName = "East US",
                FailoverPriority = 0,
                IsZoneRedundant = false,
            },
        },
        Capabilities = new[]
        {
            new DocumentDBCapabilityArgs
            {
                Name = "EnableServerless",
            },
        },
        EnableAutomaticFailover = false,
        EnableMultipleWriteLocations = false,
        // Azure defaults that need to be specified to avoid diffs
        AnalyticalStorageConfiguration = new AnalyticalStorageConfigurationArgs
        {
            SchemaType = AnalyticalStorageSchemaType.WellDefined,
        },
        BackupPolicy = new PeriodicModeBackupPolicyArgs
        {
            Type = "Periodic",
            PeriodicModeProperties = new PeriodicModePropertiesArgs
            {
                BackupIntervalInMinutes = 240,
                BackupRetentionIntervalInHours = 8,
                BackupStorageRedundancy = BackupStorageRedundancy.Geo,
            },
        },
        DefaultIdentity = "FirstPartyIdentity",
        DisableKeyBasedMetadataWriteAccess = false,
        DisableLocalAuth = false,
        EnableAnalyticalStorage = false,
        EnableFreeTier = false,
        EnablePartitionMerge = false,
        Identity = new DocumentDBManagedServiceIdentityArgs
        {
            Type = ResourceIdentityType.None,
        },
        IsVirtualNetworkFilterEnabled = false,
        MinimalTlsVersion = MinimalTlsVersion.Tls12,
        NetworkAclBypass = NetworkAclBypass.None,
        PublicNetworkAccess = PublicNetworkAccess.Enabled,
    }, new CustomResourceOptions
    {
        ImportId = $"/subscriptions/{subscriptionId}/resourceGroups/{resourceGroupName}/providers/Microsoft.DocumentDB/databaseAccounts/{cosmosDbAccountName}",
    });

    // ============================================================
    // Cosmos DB SQL Database
    // ============================================================
    var cosmosDbDatabase = new SqlResourceSqlDatabase("cosmosDbDatabase", new SqlResourceSqlDatabaseArgs
    {
        AccountName = cosmosDbAccountName,
        ResourceGroupName = resourceGroupName,
        DatabaseName = cosmosDbDatabaseName,
        Resource = new SqlDatabaseResourceArgs
        {
            Id = cosmosDbDatabaseName,
        },
    }, new CustomResourceOptions
    {
        ImportId = $"/subscriptions/{subscriptionId}/resourceGroups/{resourceGroupName}/providers/Microsoft.DocumentDB/databaseAccounts/{cosmosDbAccountName}/sqlDatabases/{cosmosDbDatabaseName}",
        DependsOn = { cosmosDbAccount },
    });

    // ============================================================
    // Cosmos DB SQL Container
    // ============================================================
    var cosmosDbContainer = new SqlResourceSqlContainer("cosmosDbContainer", new SqlResourceSqlContainerArgs
    {
        AccountName = cosmosDbAccountName,
        ResourceGroupName = resourceGroupName,
        DatabaseName = cosmosDbDatabaseName,
        ContainerName = cosmosDbContainerName,
        Resource = new SqlContainerResourceArgs
        {
            Id = cosmosDbContainerName,
            PartitionKey = new ContainerPartitionKeyArgs
            {
                Paths = new[] { "/id" },
                Kind = PartitionKind.Hash,
            },
            IndexingPolicy = new IndexingPolicyArgs
            {
                IndexingMode = IndexingMode.Consistent,
                Automatic = true,
                IncludedPaths = new[]
                {
                    new IncludedPathArgs
                    {
                        Path = "/*",
                    },
                },
                ExcludedPaths = new[]
                {
                    new ExcludedPathArgs
                    {
                        Path = "/\"_etag\"/?",
                    },
                },
            },
            ConflictResolutionPolicy = new ConflictResolutionPolicyArgs
            {
                Mode = ConflictResolutionMode.LastWriterWins,
                ConflictResolutionPath = "/_ts",
                ConflictResolutionProcedure = "",
            },
        },
    }, new CustomResourceOptions
    {
        ImportId = $"/subscriptions/{subscriptionId}/resourceGroups/{resourceGroupName}/providers/Microsoft.DocumentDB/databaseAccounts/{cosmosDbAccountName}/sqlDatabases/{cosmosDbDatabaseName}/containers/{cosmosDbContainerName}",
        DependsOn = { cosmosDbDatabase },
    });

    // ============================================================
    // Application Insights
    // ============================================================
    var appInsights = new Component("appInsights", new ComponentArgs
    {
        ResourceName = applicationInsightsName,
        ResourceGroupName = resourceGroupName,
        Location = location,
        Kind = "web",
        ApplicationType = ApplicationType.Web,
        RetentionInDays = 90,
        PublicNetworkAccessForIngestion = PublicNetworkAccessType.Enabled,
        PublicNetworkAccessForQuery = PublicNetworkAccessType.Enabled,
        WorkspaceResourceId = workspaceResourceId,
    }, new CustomResourceOptions
    {
        ImportId = $"/subscriptions/{subscriptionId}/resourceGroups/{resourceGroupName}/providers/microsoft.insights/components/{applicationInsightsName}",
        IgnoreChanges = { "flowType", "requestSource" },
    });

    // ============================================================
    // App Service Plan
    // ============================================================
    var appServicePlan = new AppServicePlan("appServicePlan", new AppServicePlanArgs
    {
        Name = appServicePlanName,
        ResourceGroupName = resourceGroupName,
        Location = location,
        Kind = "linux",
        Reserved = true,
        Sku = new SkuDescriptionArgs
        {
            Name = appServicePlanSku,
            Tier = "PremiumV2",
            Size = "P1v2",
            Family = "Pv2",
            Capacity = appServicePlanCapacity,
        },
        ElasticScaleEnabled = false,
        IsSpot = false,
        MaximumElasticWorkerCount = 2,
        TargetWorkerCount = 0,
        TargetWorkerSizeId = 0,
    }, new CustomResourceOptions
    {
        ImportId = $"/subscriptions/{subscriptionId}/resourceGroups/{resourceGroupName}/providers/Microsoft.Web/serverfarms/{appServicePlanName}",
    });

    // ============================================================
    // Web App
    // ============================================================
    var webApp = new WebApp("webApp", new WebAppArgs
    {
        Name = appName,
        ResourceGroupName = resourceGroupName,
        Location = location,
        Kind = "app,linux,container",
        ServerFarmId = appServicePlan.Id,
        Reserved = true,
        HttpsOnly = true,
        Enabled = true,
        ClientAffinityEnabled = true,
        ClientCertEnabled = false,
        ClientCertMode = ClientCertMode.Required,
        ContainerSize = 0,
        DailyMemoryTimeQuota = 0,
        HostNamesDisabled = false,
        KeyVaultReferenceIdentity = "SystemAssigned",
        RedundancyMode = RedundancyMode.None,
        StorageAccountRequired = false,
        VnetContentShareEnabled = false,
        VnetImagePullEnabled = false,
        VnetRouteAllEnabled = false,
        HostNameSslStates = new[]
        {
            new HostNameSslStateArgs
            {
                Name = $"{appName}.azurewebsites.net",
                SslState = SslState.Disabled,
                HostType = HostType.Standard,
            },
            new HostNameSslStateArgs
            {
                Name = $"{appName}.scm.azurewebsites.net",
                SslState = SslState.Disabled,
                HostType = HostType.Repository,
            },
        },
        SiteConfig = new SiteConfigArgs
        {
            LinuxFxVersion = $"DOCKER|{containerImage}",
            AlwaysOn = true,
            Http20Enabled = true,
            MinTlsVersion = SupportedTlsVersions.SupportedTlsVersions_1_2,
            FtpsState = FtpsState.Disabled,
            HealthCheckPath = "/healthz",
            AutoHealEnabled = true,
            AutoHealRules = new AutoHealRulesArgs
            {
                Triggers = new AutoHealTriggersArgs
                {
                    PrivateBytesInKB = 0,
                    StatusCodes = new[]
                    {
                        new StatusCodesBasedTriggerArgs
                        {
                            Status = 500,
                            SubStatus = 0,
                            Win32Status = 0,
                            Path = "",
                            Count = 10,
                            TimeInterval = "00:05:00",
                        },
                    },
                },
                Actions = new AutoHealActionsArgs
                {
                    ActionType = AutoHealActionType.Recycle,
                    MinProcessExecutionTime = "00:00:00",
                },
            },
            AcrUseManagedIdentityCreds = false,
            AppCommandLine = "",
            DefaultDocuments = new[]
            {
                "Default.htm",
                "Default.html",
                "Default.asp",
                "index.htm",
                "index.html",
                "iisstart.htm",
                "default.aspx",
                "index.php",
                "hostingstart.html",
            },
            DetailedErrorLoggingEnabled = false,
            ElasticWebAppScaleLimit = 0,
            FunctionsRuntimeScaleMonitoringEnabled = false,
            HttpLoggingEnabled = false,
            IpSecurityRestrictions = new[]
            {
                new IpSecurityRestrictionArgs
                {
                    IpAddress = "Any",
                    Action = "Allow",
                    Priority = 2147483647,
                    Name = "Allow all",
                    Description = "Allow all access",
                },
            },
            LoadBalancing = SiteLoadBalancing.LeastRequests,
            LogsDirectorySizeLimit = 35,
            ManagedPipelineMode = ManagedPipelineMode.Integrated,
            MinimumElasticInstanceCount = 0,
            NetFrameworkVersion = "v4.0",
            NodeVersion = "",
            NumberOfWorkers = 1,
            PhpVersion = "",
            PowerShellVersion = "",
            PreWarmedInstanceCount = 0,
            PublishingUsername = $"${appName}",
            PythonVersion = "",
            RemoteDebuggingEnabled = false,
            RequestTracingEnabled = false,
            ScmIpSecurityRestrictions = new[]
            {
                new IpSecurityRestrictionArgs
                {
                    IpAddress = "Any",
                    Action = "Allow",
                    Priority = 2147483647,
                    Name = "Allow all",
                    Description = "Allow all access",
                },
            },
            ScmIpSecurityRestrictionsUseMain = false,
            ScmMinTlsVersion = SupportedTlsVersions.SupportedTlsVersions_1_2,
            ScmType = ScmType.None,
            Use32BitWorkerProcess = true,
            VirtualApplications = new[]
            {
                new VirtualApplicationArgs
                {
                    VirtualPath = "/",
                    PhysicalPath = "site\\wwwroot",
                    PreloadEnabled = true,
                },
            },
            VnetName = "",
            VnetPrivatePortsCount = 0,
            VnetRouteAllEnabled = false,
            WebSocketsEnabled = false,
        },
    }, new CustomResourceOptions
    {
        ImportId = $"/subscriptions/{subscriptionId}/resourceGroups/{resourceGroupName}/providers/Microsoft.Web/sites/{appName}",
        DependsOn = { appServicePlan, appInsights, cosmosDbAccount },
        IgnoreChanges = { "customDomainVerificationId" },
    });

    // Get Cosmos DB keys for app settings
    var cosmosDbKeys = ListDatabaseAccountKeys.Invoke(new ListDatabaseAccountKeysInvokeArgs
    {
        AccountName = cosmosDbAccountName,
        ResourceGroupName = resourceGroupName,
    });

    // ============================================================
    // Web App Application Settings
    // ============================================================
    var webAppSettings = new WebAppApplicationSettings("webAppSettings", new WebAppApplicationSettingsArgs
    {
        Name = appName,
        ResourceGroupName = resourceGroupName,
        Properties = 
        {
            { "WEBSITES_ENABLE_APP_SERVICE_STORAGE", "false" },
            { "DOCKER_REGISTRY_SERVER_URL", "https://index.docker.io" },
            { "WEBSITES_PORT", containerPort.ToString() },
            { "APPINSIGHTS_INSTRUMENTATIONKEY", appInsights.InstrumentationKey },
            { "APPLICATIONINSIGHTS_CONNECTION_STRING", appInsights.ConnectionString },
            { "COSMOS_DB_ENDPOINT", cosmosDbAccount.DocumentEndpoint },
            { "COSMOS_DB_KEY", cosmosDbKeys.Apply(k => k.PrimaryMasterKey) },
            { "COSMOS_DB_DATABASE", cosmosDbDatabaseName },
            { "COSMOS_DB_CONTAINER", cosmosDbContainerName },
        },
    }, new CustomResourceOptions
    {
        ImportId = $"/subscriptions/{subscriptionId}/resourceGroups/{resourceGroupName}/providers/Microsoft.Web/sites/{appName}/config/appsettings",
        DependsOn = { webApp },
    });

    // ============================================================
    // Outputs (matching ARM template outputs)
    // ============================================================
    return new Dictionary<string, object?>
    {
        ["webAppUrl"] = webApp.DefaultHostName.Apply(h => $"https://{h}"),
        ["webAppName"] = webApp.Name,
        ["cosmosDbEndpoint"] = cosmosDbAccount.DocumentEndpoint,
        ["applicationInsightsKey"] = appInsights.InstrumentationKey,
    };
});
