namespace Implem.ParameterAccessor.Parts
{
    public class MagicLink
    {
        public bool Enabled;
        public bool Default;
        public bool AutoCreateUser;
        public int TokenExpirationMinutes = 15;
        public int ResendIntervalSeconds = 60;
    }
}
