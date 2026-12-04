# Development launcher; extraction always uses Microsoft Foundry.
function Initialize-ApolloLaunchEnvironment([string]$projectRoot) {
    $dotnetEnvironment = [Environment]::GetEnvironmentVariable('DOTNET_ENVIRONMENT')
    $aspnetEnvironment = [Environment]::GetEnvironmentVariable('ASPNETCORE_ENVIRONMENT')
    if ($dotnetEnvironment -and $aspnetEnvironment -and $dotnetEnvironment -ine $aspnetEnvironment) {
        throw 'DOTNET_ENVIRONMENT and ASPNETCORE_ENVIRONMENT conflict. Choose one environment before launching.'
    }
    $selectedEnvironment = if ($dotnetEnvironment) { $dotnetEnvironment } elseif ($aspnetEnvironment) { $aspnetEnvironment } else { 'Development' }
    $env:DOTNET_ENVIRONMENT = $selectedEnvironment
    $env:ASPNETCORE_ENVIRONMENT = $selectedEnvironment
    if ($env:Extraction__Provider -and $env:Extraction__Provider -ine 'MicrosoftFoundry') {
        throw 'Microsoft Foundry is the sole extraction provider. Remove the obsolete Extraction__Provider override.'
    }
    [pscustomobject]@{ environment = $selectedEnvironment; primaryProvider = 'MicrosoftFoundry'; secretsPrinted = $false }
}
