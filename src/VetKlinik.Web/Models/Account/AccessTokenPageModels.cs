using VetKlinik.Web.Domain;

namespace VetKlinik.Web.Models.Account;

public record AccessTokensPageModel(IReadOnlyList<AccessToken> Tokens, AccessTokenFormModel Form, string McpUrl);

public record AccessTokenCreatedModel(AccessToken Token, string PlainText, string McpUrl);
