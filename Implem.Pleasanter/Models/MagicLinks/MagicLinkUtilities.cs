using Implem.DefinitionAccessor;
using Implem.Libraries.DataSources.SqlServer;
using Implem.Libraries.Utilities;
using Implem.Pleasanter.Libraries.DataSources;
using Implem.Pleasanter.Libraries.DataTypes;
using Implem.Pleasanter.Libraries.Html;
using Implem.Pleasanter.Libraries.HtmlParts;
using Implem.Pleasanter.Libraries.Requests;
using Implem.Pleasanter.Libraries.Responses;
using Implem.Pleasanter.Libraries.Security;
using Implem.Pleasanter.Libraries.Settings;
using System;
using System.Data;
using System.Linq;
using System.Security.Cryptography;

namespace Implem.Pleasanter.Models
{
    public static class MagicLinkUtilities
    {
        private class TokenRow
        {
            public string TokenHash;
            public string MailAddress;
            public int UserId;
            public int TenantId;
            public string ReturnUrl;
            public DateTime ExpirationTime;
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        public static bool Available()
        {
            return Parameters.Authentication.MagicLinkParameters?.Enabled == true
                && MailConfigured()
                && !Authentications.SAML();
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        public static bool DefaultEnabled()
        {
            return Available()
                && Parameters.Authentication.MagicLinkParameters.Default;
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        private static bool AutoCreateEnabled()
        {
            return Available()
                && Parameters.Authentication.MagicLinkParameters.AutoCreateUser;
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        private static bool MailConfigured()
        {
            switch (Parameters.Mail.Provider)
            {
                case ParameterAccessor.Parts.MailProvider.Smtp:
                    return !Parameters.Mail.SmtpHost.IsNullOrEmpty();
                case ParameterAccessor.Parts.MailProvider.SendGrid:
                    return !(Parameters.Mail.SendGrid?.ApiKey).IsNullOrEmpty();
                case ParameterAccessor.Parts.MailProvider.AwsSes:
                    return !(Parameters.Mail.AwsSes?.AccessKeyId).IsNullOrEmpty();
                default:
                    return false;
            }
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        private static int TokenExpirationMinutes()
        {
            return Math.Max(
                1,
                Parameters.Authentication.MagicLinkParameters.TokenExpirationMinutes);
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        private static int ResendIntervalSeconds()
        {
            return Math.Max(
                0,
                Parameters.Authentication.MagicLinkParameters.ResendIntervalSeconds);
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        public static string Request(Context context, string returnUrl)
        {
            if (!Available())
            {
                return Messages.ResponseNotFound(context: context).ToJson();
            }
            var mailAddress = NormalizeMailAddress(
                context.Forms.Data("MagicLinkMailAddress"));
            if (IsMailAddress(mailAddress))
            {
                TrySend(
                    context: context,
                    mailAddress: mailAddress,
                    returnUrl: returnUrl);
            }
            return new ResponseCollection(context: context)
                .Message(
                    message: new Message(
                        id: "MagicLinkSent",
                        text: Displays.MagicLinkSent(context: context),
                        css: "alert-success"),
                    target: "#LoginMessage")
                .ToJson();
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        private static void TrySend(Context context, string mailAddress, string returnUrl)
        {
            try
            {
                var users = FindUsersByMailAddress(
                    context: context,
                    mailAddress: mailAddress);
                var userId = 0;
                var tenantId = 0;
                var name = string.Empty;
                if (users.Count == 1)
                {
                    userId = users[0].UserId;
                    tenantId = users[0].TenantId;
                    name = users[0].Name;
                }
                else if (users.Count > 1)
                {
                    // The same address belongs to more than one user.
                    // Do not send a link because the target account is ambiguous.
                    return;
                }
                else if (!AutoCreateEnabled())
                {
                    return;
                }
                else
                {
                    tenantId = DefaultTenantId(context: context);
                    if (tenantId == 0)
                    {
                        return;
                    }
                }
                var lastCreatedTime = LastCreatedTime(
                    context: context,
                    mailAddress: mailAddress);
                if (lastCreatedTime != null
                    && (DateTime.Now - lastCreatedTime.Value).TotalSeconds
                        < ResendIntervalSeconds())
                {
                    return;
                }
                InvalidateTokens(
                    context: context,
                    mailAddress: mailAddress);
                CleanupTokens(context: context);
                var token = GenerateToken();
                InsertToken(
                    context: context,
                    tokenHash: token.Sha512Cng(),
                    mailAddress: mailAddress,
                    userId: userId,
                    tenantId: tenantId,
                    returnUrl: returnUrl,
                    expirationTime: DateTime.Now.AddMinutes(TokenExpirationMinutes()));
                SendMail(
                    context: context,
                    mailAddress: mailAddress,
                    name: name,
                    token: token);
            }
            catch (Exception e)
            {
                // Never change the outward response, even if sending fails.
                _ = new SysLogModel(
                    context: context,
                    e: e);
            }
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        public static string HtmlConfirm(Context context, string token)
        {
            if (!Available()
                || SelectToken(
                    context: context,
                    tokenHash: token?.Sha512Cng()) == null)
            {
                return null;
            }
            var ss = SiteSettingsUtilities.UsersSiteSettings(context: context);
            var hb = new HtmlBuilder();
            return hb.Template(
                context: context,
                ss: ss,
                view: null,
                useBreadcrumb: false,
                useTitle: false,
                useSearch: false,
                useNavigationMenu: false,
                referenceType: "Users",
                title: string.Empty,
                action: () => hb
                    .Form(
                        attributes: new HtmlAttributes()
                            .Id("MainForm")
                            .Class("main-form")
                            .Action(Locations.Raw(
                                context: context,
                                parts: new string[]
                                {
                                    "users",
                                    "_action_"
                                }))
                            .DataEnter("#MagicLinkConfirm"),
                        action: () => hb
                            .Div(
                                id: "LoginLogo",
                                action: context.ThemeVersionOver2_0()
                                    ? () => hb
                                        .HeaderLogo(
                                            context: context,
                                            ss: ss)
                                    : (Action)null)
                            .FieldSet(id: "LoginFieldSet", action: () => hb
                                .Div(
                                    id: "Logins",
                                    action: () => hb
                                        .Div(
                                            id: "MagicLinkConfirmGuide",
                                            action: () => hb
                                                .P(action: () => hb
                                                    .Text(text: Displays
                                                        .MagicLinkConfirmGuide(
                                                            context: context))))
                                        .Hidden(
                                            controlId: "MagicLinkToken",
                                            value: token,
                                            alwaysSend: true)
                                        .Div(id: "LoginCommands", action: () => hb
                                            .Button(
                                                controlId: "MagicLinkConfirm",
                                                controlCss: "button-icon button-right-justified button-positive",
                                                text: Displays.Login(context: context),
                                                onClick: "$p.send($(this));",
                                                icon: "ui-icon-unlocked",
                                                action: "MagicLinkLogin",
                                                method: "post",
                                                type: "submit")))))
                    .P(
                        id: "LoginMessage",
                        css: "message-form-bottom"))
                .ToString();
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        public static string Authenticate(Context context)
        {
            var consumed = Consume(
                context: context,
                token: context.Forms.Data("MagicLinkToken"));
            if (consumed == null)
            {
                return new ResponseCollection(context: context)
                    .Message(
                        message: new Message(
                            id: "MagicLinkInvalid",
                            text: Displays.MagicLinkInvalid(context: context),
                            css: "alert-error"),
                        target: "#LoginMessage")
                    .ToJson();
            }
            return consumed.Value.user.Authenticate(
                context: context,
                returnUrl: consumed.Value.returnUrl,
                isAuthenticationByMail: false,
                isAuthenticationByPasskey: true);
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        private static (UserModel user, string returnUrl)? Consume(
            Context context, string token)
        {
            if (!Available()
                || token.IsNullOrEmpty())
            {
                return null;
            }
            var row = SelectToken(
                context: context,
                tokenHash: token.Sha512Cng());
            if (row == null)
            {
                return null;
            }
            if (row.ExpirationTime <= DateTime.Now)
            {
                DeleteToken(
                    context: context,
                    tokenHash: row.TokenHash);
                return null;
            }
            // Claim the token first so that it can be used only once.
            if (DeleteToken(
                context: context,
                tokenHash: row.TokenHash) != 1)
            {
                return null;
            }
            var ss = SiteSettingsUtilities.UsersSiteSettings(context: context);
            UserModel user = null;
            if (row.UserId > 0)
            {
                user = LoadUser(
                    context: context,
                    ss: ss,
                    userId: row.UserId);
            }
            if (user == null)
            {
                var users = FindUsersByMailAddress(
                    context: context,
                    mailAddress: row.MailAddress)
                        .Where(o => o.TenantId == row.TenantId)
                        .ToList();
                if (users.Count == 1)
                {
                    user = users[0];
                }
                else if (users.Count == 0
                    && AutoCreateEnabled())
                {
                    user = CreateUser(
                        context: context,
                        ss: ss,
                        tenantId: row.TenantId,
                        mailAddress: row.MailAddress);
                }
            }
            if (user == null
                || user.Disabled)
            {
                return null;
            }
            return (user, IsLocalUrl(row.ReturnUrl)
                ? row.ReturnUrl
                : string.Empty);
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        private static UserModel CreateUser(
            Context context, SiteSettings ss, int tenantId, string mailAddress)
        {
            if (context.ContractSettings.UsersLimit(context: context))
            {
                return null;
            }
            var existing = FindUserByLoginId(
                context: context,
                ss: ss,
                tenantId: tenantId,
                loginId: mailAddress);
            if (existing != null)
            {
                return existing;
            }
            var name = mailAddress.Split('@')[0];
            if (name.IsNullOrEmpty())
            {
                name = mailAddress;
            }
            Repository.ExecuteNonQuery(
                context: context,
                transactional: true,
                statements: new SqlStatement[]
                {
                    Rds.InsertUsers(
                        param: Rds.UsersParam()
                            .TenantId(tenantId)
                            .LoginId(mailAddress)
                            .Name(name)
                            .Password(GenerateToken().Sha512Cng())
                            .DeptId(0)
                            .FirstAndLastNameOrder(1)
                            .Disabled(false)
                            .TenantManager(false)),
                    Rds.InsertMailAddresses(
                        param: Rds.MailAddressesParam()
                            .OwnerId(sub: Rds.SelectUsers(
                                column: Rds.UsersColumn().UserId(),
                                where: Rds.UsersWhere()
                                    .TenantId(tenantId)
                                    .LoginId(mailAddress)))
                            .OwnerType("Users")
                            .MailAddress(mailAddress)),
                    StatusUtilities.UpdateStatus(
                        tenantId: tenantId,
                        type: StatusUtilities.Types.UsersUpdated)
                });
            return FindUserByLoginId(
                context: context,
                ss: ss,
                tenantId: tenantId,
                loginId: mailAddress);
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        private static UserModel FindUserByLoginId(
            Context context, SiteSettings ss, int tenantId, string loginId)
        {
            var user = new UserModel(
                context: context,
                ss: ss)
                    .Get(
                        context: context,
                        ss: ss,
                        where: Rds.UsersWhere()
                            .TenantId(tenantId)
                            .Add(
                                name: "LoginId",
                                value: loginId,
                                raw: "(lower(\"Users\".\"LoginId\") = lower(@LoginId))"));
            return user.AccessStatus == Databases.AccessStatuses.Selected
                ? user
                : null;
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        private static UserModel LoadUser(Context context, SiteSettings ss, int userId)
        {
            var user = new UserModel(
                context: context,
                ss: ss,
                userId: userId)
                    .Get(
                        context: context,
                        ss: ss,
                        where: Rds.UsersWhere().UserId(userId));
            return user.AccessStatus == Databases.AccessStatuses.Selected
                ? user
                : null;
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        private static System.Collections.Generic.List<UserModel> FindUsersByMailAddress(
            Context context, string mailAddress)
        {
            var ss = SiteSettingsUtilities.UsersSiteSettings(context: context);
            var ownerIds = Repository.ExecuteTable(
                context: context,
                statements: Rds.SelectMailAddresses(
                    column: Rds.MailAddressesColumn().OwnerId(),
                    where: Rds.MailAddressesWhere()
                        .OwnerType("Users")
                        .Add(
                            name: "MailAddress",
                            value: mailAddress,
                            raw: "(lower(\"MailAddresses\".\"MailAddress\") = lower(@MailAddress))")))
                                .AsEnumerable()
                                .Select(o => Convert.ToInt32(o["OwnerId"]))
                                .Distinct()
                                .ToList();
            return ownerIds
                .Select(userId => LoadUser(
                    context: context,
                    ss: ss,
                    userId: userId))
                .Where(user => user != null
                    && !user.Disabled)
                .ToList();
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        private static int DefaultTenantId(Context context)
        {
            if (context.TenantId > 0)
            {
                return context.TenantId;
            }
            var tenantIds = Repository.ExecuteTable(
                context: context,
                statements: Rds.SelectTenants(
                    column: Rds.TenantsColumn().TenantId()))
                        .AsEnumerable()
                        .Select(o => Convert.ToInt32(o["TenantId"]))
                        .ToList();
            return tenantIds.Count == 1
                ? tenantIds[0]
                : 0;
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        private static void SendMail(
            Context context, string mailAddress, string name, string token)
        {
            var language = context.Language;
            new OutgoingMailModel()
            {
                Title = new Title(Displays.MagicLinkMailSubject(
                    context: context)),
                Body = Displays.MagicLinkMailBody(context: context)
                    .Replace(
                        "[MagicLinkUrl]",
                        Locations.MagicLinkUri(
                            context: context,
                            token: token))
                    .Replace(
                        "[ExpirationMinutes]",
                        TokenExpirationMinutes().ToString()),
                From = MimeKit.MailboxAddress.Parse(Parameters
                    .Mail
                    .SupportFrom),
                To = name.IsNullOrEmpty()
                    ? mailAddress
                    : $"\"{name}\" <{mailAddress}>"
            }.Send(
                context: context,
                ss: new SiteSettings());
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        private static string GenerateToken()
        {
            // Use lowercase hex so that the token survives Locations.Get,
            // which lowercases the whole URL including the query string.
            return Convert.ToHexString(RandomNumberGenerator.GetBytes(32))
                .ToLowerInvariant();
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        private static string NormalizeMailAddress(string mailAddress)
        {
            return mailAddress?.Trim().ToLowerInvariant();
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        private static bool IsMailAddress(string mailAddress)
        {
            if (mailAddress.IsNullOrEmpty()
                || mailAddress.Length > 256
                || mailAddress.Any(o => char.IsWhiteSpace(o)))
            {
                return false;
            }
            try
            {
                return new System.Net.Mail.MailAddress(mailAddress).Address
                    == mailAddress;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        private static bool IsLocalUrl(string url)
        {
            return !url.IsNullOrEmpty()
                && url.StartsWith("/")
                && !url.StartsWith("//")
                && !url.StartsWith("/\\");
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        private static void InsertToken(
            Context context,
            string tokenHash,
            string mailAddress,
            int userId,
            int tenantId,
            string returnUrl,
            DateTime expirationTime)
        {
            Repository.ExecuteNonQuery(
                context: context,
                statements: new SqlStatement(
                    commandText: "insert into \"MagicLinkTokens\" (\"TokenHash\", \"MailAddress\", \"UserId\", \"TenantId\", \"ReturnUrl\", \"ExpirationTime\", \"Creator\", \"Updator\", \"CreatedTime\", \"UpdatedTime\") values (@TokenHash, @MailAddress, @UserId, @TenantId, @ReturnUrl, @ExpirationTime, 0, 0, @Now, @Now)",
                    param: new SqlParamCollection
                    {
                        { "TokenHash", tokenHash },
                        { "MailAddress", mailAddress },
                        { "UserId", userId },
                        { "TenantId", tenantId },
                        { "ReturnUrl", returnUrl ?? string.Empty },
                        { "ExpirationTime", expirationTime },
                        { "Now", DateTime.Now }
                    }));
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        private static TokenRow SelectToken(Context context, string tokenHash)
        {
            if (tokenHash.IsNullOrEmpty())
            {
                return null;
            }
            var dataRow = Repository.ExecuteTable(
                context: context,
                statements: new SqlStatement(
                    commandText: "select \"TokenHash\", \"MailAddress\", \"UserId\", \"TenantId\", \"ReturnUrl\", \"ExpirationTime\" from \"MagicLinkTokens\" where \"TokenHash\" = @TokenHash",
                    param: new SqlParamCollection
                    {
                        { "TokenHash", tokenHash }
                    }))
                        .AsEnumerable()
                        .FirstOrDefault();
            return dataRow == null
                ? null
                : new TokenRow
                {
                    TokenHash = dataRow["TokenHash"].ToString(),
                    MailAddress = dataRow["MailAddress"].ToString(),
                    UserId = Convert.ToInt32(dataRow["UserId"]),
                    TenantId = Convert.ToInt32(dataRow["TenantId"]),
                    ReturnUrl = dataRow["ReturnUrl"].ToString(),
                    ExpirationTime = Convert.ToDateTime(dataRow["ExpirationTime"])
                };
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        private static int DeleteToken(Context context, string tokenHash)
        {
            return Repository.ExecuteNonQuery(
                context: context,
                statements: new SqlStatement(
                    commandText: "delete from \"MagicLinkTokens\" where \"TokenHash\" = @TokenHash",
                    param: new SqlParamCollection
                    {
                        { "TokenHash", tokenHash }
                    }));
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        private static DateTime? LastCreatedTime(Context context, string mailAddress)
        {
            var value = Repository.ExecuteTable(
                context: context,
                statements: new SqlStatement(
                    commandText: "select max(\"CreatedTime\") from \"MagicLinkTokens\" where \"MailAddress\" = @MailAddress",
                    param: new SqlParamCollection
                    {
                        { "MailAddress", mailAddress }
                    }))
                        .AsEnumerable()
                        .FirstOrDefault()?[0];
            return value == null
                || value == DBNull.Value
                ? null
                : (DateTime?)Convert.ToDateTime(value);
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        private static void InvalidateTokens(Context context, string mailAddress)
        {
            Repository.ExecuteNonQuery(
                context: context,
                statements: new SqlStatement(
                    commandText: "update \"MagicLinkTokens\" set \"ExpirationTime\" = @Now where \"MailAddress\" = @MailAddress and \"ExpirationTime\" > @Now",
                    param: new SqlParamCollection
                    {
                        { "MailAddress", mailAddress },
                        { "Now", DateTime.Now }
                    }));
        }

        /// <summary>
        /// Fixed:
        /// </summary>
        private static void CleanupTokens(Context context)
        {
            Repository.ExecuteNonQuery(
                context: context,
                statements: new SqlStatement(
                    commandText: "delete from \"MagicLinkTokens\" where \"ExpirationTime\" < @Threshold",
                    param: new SqlParamCollection
                    {
                        { "Threshold", DateTime.Now.AddDays(-1) }
                    }));
        }
    }
}
