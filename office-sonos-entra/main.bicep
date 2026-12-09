extension 'br:mcr.microsoft.com/bicep/extensions/microsoftgraph/v1.0:1.0.0'

targetScope = 'resourceGroup'

@description('Application name shown for the Office Sonos API registration.')
param apiDisplayName string = 'Office Sonos API'

@description('Application name shown for the Office Sonos SPA registration.')
param spaDisplayName string = 'Office Sonos SPA'

@description('Path segment appended to the tenant ID to create a tenant-unique API identifier URI.')
@minLength(1)
param apiIdentifierUriPath string = 'office-sonos-entra'

@description('Redirect URIs for the SPA. Add the deployed application origin before production use.')
param spaRedirectUris array = [
  'http://localhost:5173'
]

@description('Group object IDs assigned the Sonos.Controller app role.')
param controllerGroupObjectIds array = []

@description('Group object IDs assigned the Sonos.Administrator app role.')
param administratorGroupObjectIds array = []

@description('Grant tenant-wide admin consent to the SPA for access_as_user.')
param grantTenantWideConsent bool = true

var tenantId = tenant().tenantId
var apiIdentifierUri = 'api://${tenantId}/${apiIdentifierUriPath}'
var accessAsUserScopeId = guid(tenantId, apiIdentifierUri, 'access_as_user')
var controllerRoleId = guid(tenantId, apiIdentifierUri, 'Sonos.Controller')
var administratorRoleId = guid(tenantId, apiIdentifierUri, 'Sonos.Administrator')

resource apiApplication 'Microsoft.Graph/applications@v1.0' = {
  displayName: apiDisplayName
  uniqueName: 'office-sonos-entra-api-${uniqueString(tenantId, apiIdentifierUri)}'
  signInAudience: 'AzureADMyOrg'
  identifierUris: [
    apiIdentifierUri
  ]
  api: {
    requestedAccessTokenVersion: 1
    oauth2PermissionScopes: [
      {
        id: accessAsUserScopeId
        adminConsentDescription: 'Allow the app to access the Office Sonos API as the signed-in user.'
        adminConsentDisplayName: 'Access Office Sonos'
        isEnabled: true
        type: 'User'
        userConsentDescription: 'Allow this app to access the Office Sonos API on your behalf.'
        userConsentDisplayName: 'Access Office Sonos'
        value: 'access_as_user'
      }
    ]
  }
  appRoles: [
    {
      allowedMemberTypes: [
        'User'
      ]
      description: 'Allows the user to control Sonos playback.'
      displayName: 'Sonos Controller'
      id: controllerRoleId
      isEnabled: true
      value: 'Sonos.Controller'
    }
    {
      allowedMemberTypes: [
        'User'
      ]
      description: 'Allows the user to administer the shared Sonos connection.'
      displayName: 'Sonos Administrator'
      id: administratorRoleId
      isEnabled: true
      value: 'Sonos.Administrator'
    }
  ]
}

resource spaApplication 'Microsoft.Graph/applications@v1.0' = {
  displayName: spaDisplayName
  uniqueName: 'office-sonos-entra-spa-${uniqueString(tenantId, apiIdentifierUri)}'
  signInAudience: 'AzureADMyOrg'
  spa: {
    redirectUris: spaRedirectUris
  }
  requiredResourceAccess: [
    {
      resourceAppId: apiApplication.appId
      resourceAccess: [
        {
          id: accessAsUserScopeId
          type: 'Scope'
        }
      ]
    }
  ]
}

resource apiServicePrincipal 'Microsoft.Graph/servicePrincipals@v1.0' = {
  appId: apiApplication.appId
  displayName: apiDisplayName
}

resource spaServicePrincipal 'Microsoft.Graph/servicePrincipals@v1.0' = {
  appId: spaApplication.appId
  displayName: spaDisplayName
}

resource controllerGroupAssignments 'Microsoft.Graph/appRoleAssignedTo@v1.0' = [for groupId in controllerGroupObjectIds: {
  appRoleId: controllerRoleId
  principalId: groupId
  resourceDisplayName: apiDisplayName
  resourceId: apiServicePrincipal.id
}]

resource administratorGroupAssignments 'Microsoft.Graph/appRoleAssignedTo@v1.0' = [for groupId in administratorGroupObjectIds: {
  appRoleId: administratorRoleId
  principalId: groupId
  resourceDisplayName: apiDisplayName
  resourceId: apiServicePrincipal.id
}]

resource spaApiConsent 'Microsoft.Graph/oauth2PermissionGrants@v1.0' = if (grantTenantWideConsent) {
  clientId: spaServicePrincipal.id
  consentType: 'AllPrincipals'
  resourceId: apiServicePrincipal.id
  scope: 'access_as_user'
}

output tenantId string = tenantId
output apiClientId string = apiApplication.appId
output apiAudience string = apiIdentifierUri
output apiScope string = '${apiIdentifierUri}/access_as_user'
output spaClientId string = spaApplication.appId
output apiServicePrincipalId string = apiServicePrincipal.id
output spaServicePrincipalId string = spaServicePrincipal.id
