namespace SahaNet.E2E.Tests;

/// <summary>Yalnız SAHANET_E2E=1 iken çalışır; aksi halde temiz biçimde atlanır.</summary>
public sealed class E2EFactAttribute : FactAttribute
{
    public E2EFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("SAHANET_E2E") != "1")
            Skip = "E2E testleri için SAHANET_E2E=1 ayarlayın (Docker laboratuvarı ayakta olmalı).";
    }
}
