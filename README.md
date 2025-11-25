# Azure Web Application with Cosmos DB - ARM Template

This repository contains Azure Resource Manager (ARM) templates to deploy a containerized web application using Azure App Service with Cosmos DB backend.

## Architecture

The deployment includes the following Azure resources:

- **Azure App Service Plan (Linux)**: Hosts the containerized application with configurable SKU and instance count for load balancing
- **Azure App Service (Web App)**: Runs the podinfo container from Docker Hub
- **Azure Cosmos DB**: NoSQL database (Serverless) with SQL API
- **Application Insights**: Application monitoring and telemetry
- **Built-in Load Balancing**: Automatic load distribution across App Service instances

## Features

- **Containerized Application**: Uses the `stefanprodan/podinfo` container from Docker Hub
- **Horizontal Scaling**: Configure multiple instances (1-10) for load balancing
- **High Availability**: Multi-instance deployment with automatic load balancing
- **HTTPS Only**: Enforces secure connections
- **Health Checks**: Automatic health monitoring with auto-heal capabilities
- **Monitoring**: Application Insights integration for telemetry and diagnostics
- **Serverless Database**: Cosmos DB in serverless mode for cost efficiency

## Prerequisites

- Azure CLI installed ([Install Azure CLI](https://docs.microsoft.com/en-us/cli/azure/install-azure-cli))
- An active Azure subscription
- Appropriate permissions to create resources in Azure

## Parameters

| Parameter | Description | Default | Required |
|-----------|-------------|---------|----------|
| `appName` | Name of the web application | - | Yes |
| `location` | Azure region for deployment | Resource group location | No |
| `appServicePlanSku` | App Service Plan SKU (B1, S1, P1V2, etc.) | P1V2 | No |
| `appServicePlanCapacity` | Number of instances (1-10) | 2 | No |
| `cosmosDbAccountName` | Cosmos DB account name | - | Yes |
| `cosmosDbDatabaseName` | Cosmos DB database name | appdb | No |
| `cosmosDbContainerName` | Cosmos DB container name | items | No |
| `containerImage` | Docker container image | stefanprodan/podinfo:latest | No |
| `containerPort` | Port the container listens on | 9898 | No |

## Deployment Instructions

### Option 1: Deploy using Azure CLI

1. **Clone or download this repository**

2. **Login to Azure**
   ```bash
   az login
   ```

3. **Create a resource group**
   ```bash
   az group create \
     --name myResourceGroup \
     --location eastus
   ```

4. **Update the parameters file** (`azuredeploy.parameters.json`)

   Ensure the following values are unique:
   - `appName`: Must be globally unique (used for the web app URL)
   - `cosmosDbAccountName`: Must be globally unique and lowercase

5. **Deploy the template**
   ```bash
   az deployment group create \
     --resource-group myResourceGroup \
     --template-file azuredeploy.json \
     --parameters azuredeploy.parameters.json
   ```

### Option 2: Deploy using Azure Portal

1. **Navigate to Azure Portal**: [portal.azure.com](https://portal.azure.com)
2. **Create a Resource** > **Template deployment (deploy using custom templates)**
3. **Build your own template in the editor**
4. **Copy and paste** the contents of `azuredeploy.json`
5. **Save** and fill in the required parameters
6. **Review + Create** > **Create**

### Option 3: Deploy with inline parameters

```bash
az deployment group create \
  --resource-group myResourceGroup \
  --template-file azuredeploy.json \
  --parameters \
    appName=myuniqueapp123 \
    cosmosDbAccountName=myuniquecosmosdb123 \
    appServicePlanCapacity=3 \
    appServicePlanSku=P1V2
```

## Post-Deployment

### Access Your Application

After deployment completes, you can access your application at:
```
https://<appName>.azurewebsites.net
```

The deployment outputs will include:
- `webAppUrl`: Direct URL to your web application
- `cosmosDbEndpoint`: Cosmos DB endpoint URL
- `applicationInsightsKey`: Application Insights instrumentation key

To view outputs:
```bash
az deployment group show \
  --resource-group myResourceGroup \
  --name azuredeploy \
  --query properties.outputs
```

### Verify Deployment

1. **Check the web app**:
   ```bash
   curl https://<appName>.azurewebsites.net
   ```

2. **View Application Insights**:
   - Navigate to the Application Insights resource in Azure Portal
   - Check Live Metrics for real-time monitoring

3. **Scale the application** (if needed):
   ```bash
   az appservice plan update \
     --name <appName>-plan \
     --resource-group myResourceGroup \
     --number-of-workers 5
   ```

## Podinfo Container

The [podinfo](https://github.com/stefanprodan/podinfo) container is a tiny web application used for testing and demonstrations. It provides:

- Health checks at `/healthz`
- Readiness checks at `/readyz`
- Metrics endpoint at `/metrics`
- Various API endpoints for testing

## Environment Variables

The following environment variables are automatically configured for your container:

- `COSMOS_DB_ENDPOINT`: Cosmos DB connection endpoint
- `COSMOS_DB_KEY`: Cosmos DB primary key
- `COSMOS_DB_DATABASE`: Database name
- `COSMOS_DB_CONTAINER`: Container name
- `APPINSIGHTS_INSTRUMENTATIONKEY`: Application Insights key
- `APPLICATIONINSIGHTS_CONNECTION_STRING`: Application Insights connection string

## Load Balancing

Azure App Service provides built-in load balancing across all instances. When you set `appServicePlanCapacity` to 2 or more, Azure automatically:

- Distributes incoming requests across instances
- Provides session affinity (if needed via ARR Affinity)
- Performs health checks and routes traffic only to healthy instances
- Handles instance failures gracefully

## Monitoring and Scaling

### Auto-Scaling

To enable auto-scaling based on metrics:

```bash
az monitor autoscale create \
  --resource-group myResourceGroup \
  --resource <appName>-plan \
  --resource-type Microsoft.Web/serverfarms \
  --name autoscale-plan \
  --min-count 2 \
  --max-count 10 \
  --count 2
```

### View Logs

```bash
az webapp log tail \
  --name <appName> \
  --resource-group myResourceGroup
```

## Cost Considerations

- **App Service Plan**: Charged based on SKU and number of instances
- **Cosmos DB**: Using serverless model (pay per request)
- **Application Insights**: First 5 GB per month is free
- Consider using lower SKUs (B1, B2) for development/testing

## Cleanup

To delete all resources:

```bash
az group delete \
  --name myResourceGroup \
  --yes \
  --no-wait
```

## Customization

### Using a Different Container

Update the `containerImage` parameter in `azuredeploy.parameters.json`:

```json
"containerImage": {
  "value": "your-registry/your-image:tag"
}
```

### Using Azure Container Registry

If using a private Azure Container Registry:

1. Add container registry credentials to the web app settings
2. Update `DOCKER_REGISTRY_SERVER_URL`, `DOCKER_REGISTRY_SERVER_USERNAME`, and `DOCKER_REGISTRY_SERVER_PASSWORD` in the app settings

## Troubleshooting

### Container fails to start

1. Check container logs:
   ```bash
   az webapp log tail --name <appName> --resource-group myResourceGroup
   ```

2. Verify the container image is publicly accessible

3. Check the `WEBSITES_PORT` matches your container's exposed port

### Health check failures

- Ensure your container responds to HTTP requests on the configured port
- Podinfo responds on port 9898 by default
- Health check path is configured as `/healthz`

## Security Best Practices

- **HTTPS Only**: The template enforces HTTPS connections
- **TLS 1.2**: Minimum TLS version is set to 1.2
- **Cosmos DB Keys**: Consider using Azure Key Vault for secrets in production
- **Managed Identity**: Consider enabling managed identity for the App Service

## Additional Resources

- [Azure App Service Documentation](https://docs.microsoft.com/en-us/azure/app-service/)
- [Azure Cosmos DB Documentation](https://docs.microsoft.com/en-us/azure/cosmos-db/)
- [ARM Template Reference](https://docs.microsoft.com/en-us/azure/templates/)
- [Podinfo GitHub Repository](https://github.com/stefanprodan/podinfo)

## License

This ARM template is provided as-is for demonstration and deployment purposes.
