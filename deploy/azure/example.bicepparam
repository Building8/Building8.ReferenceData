using './main.bicep'

// Replace invalid.example image and identity settings with reviewed values.
param location = 'australiaeast'
param cliImage = 'invalid.example/reference-cli@sha256:0000000000000000000000000000000000000000000000000000000000000000'
param hostImage = 'invalid.example/reference-host@sha256:0000000000000000000000000000000000000000000000000000000000000000'
param issuer = 'https://identity.invalid.example/'
param audience = 'https://api.invalid.example'
param readScope = 'reference.read'
param sourceId = 'F2025L01097'
param serve = false
