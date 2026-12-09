using './main.bicep'

param spaRedirectUris = [
  'http://localhost:5173'
]

param controllerGroupObjectIds = []
param administratorGroupObjectIds = []
param grantTenantWideConsent = true
