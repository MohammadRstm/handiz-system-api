namespace ID_Indetails.api.Enums;

/// <summary>Who Proton tells a company fact to: everyone who uses it, or only those who see the money.</summary>
public enum ProtonFactAudience
{
    Everyone,
    /// <summary>Only holders of financial:view: a fact about prices, rates, margins or a client's payments.</summary>
    Money,
}
