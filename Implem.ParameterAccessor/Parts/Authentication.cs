using System.Collections.Generic;
namespace Implem.ParameterAccessor.Parts
{
    public class Authentication
    {
        public string Provider;
        public string DsProvider;
        public string ServiceId;
        public string ExtensionUrl;
        public bool RejectUnregisteredUser;
        public Passkey PasskeyParameters;
        public MagicLink MagicLinkParameters;
        public List<Ldap> LdapParameters;
        public Saml SamlParameters;
        public TrustedProxy TrustedProxyParameters;
    }
}