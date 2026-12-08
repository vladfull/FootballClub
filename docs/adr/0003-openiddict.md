# ADR 0003. ASP.NET Core Identity + OpenIddict

**Контекст.** Потрібні OIDC, MFA (TOTP), токени з `amr=mfa`; заміна провайдера без зміни сервісів.
**Рішення.** Identity + OpenIddict; сервіси перевіряють JWT через метадані Identity.
**Наслідки.** Сервіси не залежать від реалізації Identity.
