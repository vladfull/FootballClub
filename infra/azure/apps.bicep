param location string
param environmentId string
param environmentDomain string
param identityId string
param vaultUri string
param imagePrefix string
param imageTag string
param ghcrUser string
param smtpHost string
param ticketingMinReplicas int

var gatewayUrl = 'https://gateway.${environmentDomain}'
var staffUrl = 'https://staff-web.${environmentDomain}'
var fanUrl = 'https://fan-web.${environmentDomain}'

var secretNames = {
  identity: ['pg-identity', 'smtp-password', 'identity-signing-cert', 'identity-encryption-cert', 'client-gates', 'client-core-svc', 'client-ticketing-svc', 'bootstrap-admin-email', 'bootstrap-admin-password', 'ghcr-token']
  core: ['pg-core', 'core-role-password', 'encryption-key', 'redis', 'rabbitmq-uri', 'storage', 'client-core-svc', 'pseudonym-salt', 'smtp-password', 'ghcr-token']
  ticketing: ['pg-ticketing', 'redis', 'rabbitmq-uri', 'payments-secret', 'smtp-password', 'ghcr-token']
  analytics: ['pg-analytics', 'rabbitmq-uri', 'ghcr-token']
  gateway: ['ghcr-token']
  web: ['ghcr-token']
  rabbitmq: ['rabbitmq-password']
}

var auth = [
  { name: 'Auth__Authority', value: 'http://identity' }
  { name: 'Auth__Issuer', value: '${gatewayUrl}/' }
  { name: 'Auth__RequireHttpsMetadata', value: 'false' }
]
var smtp = [
  { name: 'Smtp__Host', value: smtpHost }
  { name: 'Smtp__Port', value: '587' }
  { name: 'Smtp__EnableSsl', value: 'true' }
  { name: 'Smtp__User', value: 'apikey' }
  { name: 'Smtp__Password', secretRef: 'smtp-password' }
]

var services = [
  {
    name: 'identity', secrets: secretNames.identity, external: false, min: 2, max: 2, cpu: '0.5', memory: '1Gi', env: concat(smtp, [
      { name: 'ConnectionStrings__Identity', secretRef: 'pg-identity' }
      { name: 'Identity__Issuer', value: '${gatewayUrl}/' }
      { name: 'Identity__SigningCertificate', secretRef: 'identity-signing-cert' }
      { name: 'Identity__EncryptionCertificate', secretRef: 'identity-encryption-cert' }
      { name: 'Clients__StaffWebOrigin', value: staffUrl }
      { name: 'Clients__FanWebOrigin', value: fanUrl }
      { name: 'Clients__Secrets__gates', secretRef: 'client-gates' }
      { name: 'Clients__Secrets__core-svc', secretRef: 'client-core-svc' }
      { name: 'Clients__Secrets__ticketing-svc', secretRef: 'client-ticketing-svc' }
      { name: 'Bootstrap__AdminEmail', secretRef: 'bootstrap-admin-email' }
      { name: 'Bootstrap__AdminPassword', secretRef: 'bootstrap-admin-password' }
      { name: 'Ui__DefaultReturn', value: staffUrl }
    ])
  }
  {
    name: 'core', secrets: secretNames.core, external: false, min: 2, max: 2, cpu: '1', memory: '2Gi', env: concat(auth, smtp, [
      { name: 'ConnectionStrings__Core', secretRef: 'pg-core' }
      { name: 'Core__RolePassword', secretRef: 'core-role-password' }
      { name: 'Database__MigrateOnStartup', value: 'true' }
      { name: 'Encryption__ActiveKeyId', value: 'k1' }
      { name: 'Encryption__Keys__k1', secretRef: 'encryption-key' }
      { name: 'Redis__ConnectionString', secretRef: 'redis' }
      { name: 'RabbitMq__Uri', secretRef: 'rabbitmq-uri' }
      { name: 'Storage__Provider', value: 'AzureBlob' }
      { name: 'Storage__ConnectionString', secretRef: 'storage' }
      { name: 'Privacy__Remote__ClientSecret', secretRef: 'client-core-svc' }
      { name: 'Privacy__Remote__TicketingUrl', value: 'http://ticketing' }
      { name: 'Privacy__PseudonymSalt', secretRef: 'pseudonym-salt' }
    ])
  }
  {
    name: 'ticketing', secrets: secretNames.ticketing, external: false, min: ticketingMinReplicas, max: 10, cpu: '1', memory: '2Gi', env: concat(auth, smtp, [
      { name: 'ConnectionStrings__Ticketing', secretRef: 'pg-ticketing' }
      { name: 'Redis__ConnectionString', secretRef: 'redis' }
      { name: 'RabbitMq__Uri', secretRef: 'rabbitmq-uri' }
      { name: 'Payments__PublicBaseUrl', value: gatewayUrl }
      { name: 'Payments__FakeSecret', secretRef: 'payments-secret' }
      { name: 'FanWeb__BaseUrl', value: fanUrl }
    ])
  }
  {
    name: 'analytics', secrets: secretNames.analytics, external: false, min: 1, max: 1, cpu: '0.5', memory: '1Gi', env: concat(auth, [
      { name: 'ConnectionStrings__Analytics', secretRef: 'pg-analytics' }
      { name: 'Database__MigrateOnStartup', value: 'true' }
      { name: 'RabbitMq__Uri', secretRef: 'rabbitmq-uri' }
    ])
  }
  {
    name: 'gateway', secrets: secretNames.gateway, external: true, min: 2, max: 4, cpu: '0.5', memory: '1Gi', env: concat(auth, [
      { name: 'Cors__Origins__0', value: staffUrl }
      { name: 'Cors__Origins__1', value: fanUrl }
      { name: 'ReverseProxy__Clusters__identity__Destinations__d1__Address', value: 'http://identity/' }
      { name: 'ReverseProxy__Clusters__core__Destinations__d1__Address', value: 'http://core/' }
      { name: 'ReverseProxy__Clusters__core__Destinations__d2__Address', value: 'http://core/' }
      { name: 'ReverseProxy__Clusters__ticketing__Destinations__d1__Address', value: 'http://ticketing/' }
      { name: 'ReverseProxy__Clusters__ticketing__Destinations__d2__Address', value: 'http://ticketing/' }
      { name: 'ReverseProxy__Clusters__analytics__Destinations__d1__Address', value: 'http://analytics/' }
      { name: 'ReverseProxy__Routes__identity__Transforms__1__RequestHeaderOriginalHost', value: 'false' }
      { name: 'ReverseProxy__Routes__identity-connect__Transforms__0__RequestHeaderOriginalHost', value: 'false' }
      { name: 'ReverseProxy__Routes__identity-wellknown__Transforms__0__RequestHeaderOriginalHost', value: 'false' }
      { name: 'ReverseProxy__Routes__identity-account__Transforms__0__RequestHeaderOriginalHost', value: 'false' }
      { name: 'ReverseProxy__Routes__identity-admin__Transforms__0__RequestHeaderOriginalHost', value: 'false' }
    ])
  }
]

resource backend 'Microsoft.App/containerApps@2024-03-01' = [for s in services: {
  name: s.name
  location: location
  identity: { type: 'UserAssigned', userAssignedIdentities: { '${identityId}': {} } }
  properties: {
    environmentId: environmentId
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: { external: s.external, targetPort: 8080, allowInsecure: !s.external, transport: 'auto' }
      registries: [{ server: 'ghcr.io', username: ghcrUser, passwordSecretRef: 'ghcr-token' }]
      secrets: [for secret in s.secrets: { name: secret, keyVaultUrl: '${vaultUri}secrets/${secret}', identity: identityId }]
    }
    template: {
      terminationGracePeriodSeconds: 40
      containers: [{
        name: s.name
        image: '${imagePrefix}/${s.name}:${imageTag}'
        resources: { cpu: json(s.cpu), memory: s.memory }
        env: concat(s.env, [
          { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
          { name: 'ASPNETCORE_FORWARDEDHEADERS_ENABLED', value: 'true' }
          { name: 'Shutdown__DrainSeconds', value: '8' }
          { name: 'Observability__OtlpMetrics', value: 'true' }
        ])
        probes: [
          { type: 'Liveness', httpGet: { path: '/health/live', port: 8080 }, periodSeconds: 10 }
          { type: 'Readiness', httpGet: { path: '/health/ready', port: 8080 }, periodSeconds: 5, failureThreshold: 2 }
          { type: 'Startup', httpGet: { path: '/health/live', port: 8080 }, periodSeconds: 5, failureThreshold: 30 }
        ]
      }]
      scale: {
        minReplicas: s.min
        maxReplicas: s.max
        rules: s.min == s.max ? [] : [{ name: 'http', http: { metadata: { concurrentRequests: '50' } } }]
      }
    }
  }
}]

resource web 'Microsoft.App/containerApps@2024-03-01' = [for app in ['staff-web', 'fan-web']: {
  name: app
  location: location
  identity: { type: 'UserAssigned', userAssignedIdentities: { '${identityId}': {} } }
  properties: {
    environmentId: environmentId
    configuration: {
      ingress: { external: true, targetPort: 80, allowInsecure: false }
      registries: [{ server: 'ghcr.io', username: ghcrUser, passwordSecretRef: 'ghcr-token' }]
      secrets: [{ name: 'ghcr-token', keyVaultUrl: '${vaultUri}secrets/ghcr-token', identity: identityId }]
    }
    template: {
      containers: [{ name: app, image: '${imagePrefix}/${app}:${imageTag}', resources: { cpu: json('0.25'), memory: '0.5Gi' } }]
      scale: { minReplicas: 2, maxReplicas: 2 }
    }
  }
}]

resource rabbit 'Microsoft.App/containerApps@2024-03-01' = {
  name: 'rabbitmq'
  location: location
  identity: { type: 'UserAssigned', userAssignedIdentities: { '${identityId}': {} } }
  properties: {
    environmentId: environmentId
    configuration: {
      ingress: { external: false, targetPort: 5672, exposedPort: 5672, transport: 'tcp' }
      secrets: [{ name: 'rabbitmq-password', keyVaultUrl: '${vaultUri}secrets/rabbitmq-password', identity: identityId }]
    }
    template: {
      containers: [{
        name: 'rabbitmq'
        image: 'rabbitmq:4-management'
        resources: { cpu: json('1'), memory: '2Gi' }
        env: [
          { name: 'RABBITMQ_DEFAULT_USER', value: 'fc' }
          { name: 'RABBITMQ_DEFAULT_PASS', secretRef: 'rabbitmq-password' }
        ]
      }]
      scale: { minReplicas: 1, maxReplicas: 1 }
    }
  }
}
