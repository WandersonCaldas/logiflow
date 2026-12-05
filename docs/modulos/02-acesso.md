# M02 · Identidade, sessões e permissões

Autenticar pessoas e vincular o trabalho a um único contexto por vez.

Pacote PK-01. Navegação Conta e Administração › Acessos ou Equipe.

## Requisitos e aceite

### RF-02-01

Autenticar, trocar contexto, consultar sessão, renovar rotação e encerrar sessões.

Regras [RN-02-01](#rn-02-01), [RN-02-02](#rn-02-02). Telas [TL-02-01](#tl-02-01), [TL-02-02](#tl-02-02), [TL-02-03](#tl-02-03). API [EP-02-01](#ep-02-01), [EP-02-02](#ep-02-02), [EP-02-03](#ep-02-03), [EP-02-04](#ep-02-04), [EP-02-05](#ep-02-05), [EP-02-06](#ep-02-06), [EP-02-07](#ep-02-07).

<a id="te-02-01"></a>**TE-02-01 · ponta a ponta** — Selecionar A e depois B produz tokens distintos. Reutilizar refresh rotacionado revoga a família e a interface retorna ao login.

### RF-02-02

Administrar convites, membros, delegações e perfis granulares em ambos os portais.

Regras [RN-02-02](#rn-02-02), [RN-02-03](#rn-02-03). Telas [TL-02-04](#tl-02-04), [TL-02-05](#tl-02-05), [TL-02-06](#tl-02-06), [TL-02-07](#tl-02-07). API [EP-02-08](#ep-02-08), [EP-02-09](#ep-02-09), [EP-02-10](#ep-02-10), [EP-02-11](#ep-02-11), [EP-02-12](#ep-02-12), [EP-02-13](#ep-02-13), [EP-02-14](#ep-02-14), [EP-02-28](#ep-02-28), [EP-02-15](#ep-02-15), [EP-02-16](#ep-02-16), [EP-02-17](#ep-02-17), [EP-02-18](#ep-02-18), [EP-02-29](#ep-02-29), [EP-02-19](#ep-02-19).

<a id="te-02-02"></a>**TE-02-02 · integração com PostgreSQL/MinIO quando aplicável** — Um administrador de C1 não concede acesso a C2, à filial sem vínculo ou capacidade administrativa. Revogar vínculo derruba sessão ativa no próximo acesso.

### RF-02-03

Recuperar credencial, alterar senha e habilitar segundo fator e códigos de recuperação.

Regras [RN-02-04](#rn-02-04). Telas [TL-02-08](#tl-02-08), [TL-02-03](#tl-02-03). API [EP-02-20](#ep-02-20), [EP-02-21](#ep-02-21), [EP-02-22](#ep-02-22), [EP-02-23](#ep-02-23), [EP-02-24](#ep-02-24), [EP-02-25](#ep-02-25).

<a id="te-02-03"></a>**TE-02-03 · ponta a ponta** — O fluxo funciona sem SMTP com entrega manual segura por administrador autorizado e não revela se endereço público existe. Um código de recuperação usado falha no segundo uso.

### RF-02-04

Emitir código de recuperação manual com trilha nos dois portais.

Regras [RN-02-03](#rn-02-03), [RN-02-04](#rn-02-04). Telas [TL-02-04](#tl-02-04), [TL-02-06](#tl-02-06). API [EP-02-26](#ep-02-26), [EP-02-27](#ep-02-27).

<a id="te-02-04"></a>**TE-02-04 · integração com PostgreSQL/MinIO quando aplicável** — Código do usuário de C2 retorna 404 para C1. Auditoria registra motivo e identificador sem o código.

### RF-02-05

Listar convites pendentes/revogados e expor perfis permitidos no portal do cliente.

Regras [RN-02-02](#rn-02-02), [RN-02-03](#rn-02-03). Telas [TL-02-04](#tl-02-04), [TL-02-06](#tl-02-06). API [EP-02-30](#ep-02-30), [EP-02-31](#ep-02-31), [EP-02-32](#ep-02-32).

<a id="te-02-05"></a>**TE-02-05 · integração com PostgreSQL/MinIO quando aplicável** — Convite do próprio cliente aparece até expirar ou ser revogado, enquanto códigos e convites de outro cliente permanecem fora da resposta.

### RF-02-06

Provisionar o primeiro administrador do cliente pelo portal administrativo e acompanhar o aceite.

Regras [RN-02-02](#rn-02-02), [RN-02-03](#rn-02-03), [RN-02-05](#rn-02-05). Telas [TL-02-09](#tl-02-09), [TL-02-07](#tl-02-07). API [EP-02-33](#ep-02-33), [EP-02-34](#ep-02-34), [EP-02-35](#ep-02-35), [EP-02-19](#ep-02-19).

<a id="te-02-06"></a>**TE-02-06 · ponta a ponta** — Após habilitar o portal, TA emite convite para cliente C1. Aceite estabelece apenas o portal C1 e permite convidar a equipe. Empresa B não pode consultar ou revogar esse convite.

## Regras de negócio

### RN-02-01

Sessão concede um portal, tenant, vínculo e, no cliente, um cliente. Seleção de filial restringe a sessão. A fase de pré-seleção permite apenas listar e trocar vínculos, completar MFA e sair.

### RN-02-02

Qualquer redução de alcance incrementa a revisão de autorização e revoga as sessões afetadas imediatamente. Sempre deve sobrar um administrador ativo da empresa. Alterações fazem auditoria.

### RN-02-03

Convite pode ser revogado antes de consumido. Expira em 48 h, tem consumo único e destinatário fixo. Entrega via SMTP configurado ou código opaco exibido uma vez ao administrador para repasse por canal verificado. Usuário existente precisa autenticar para aceitar vínculo.

### RN-02-04

Administrador da empresa, privacidade, auditor e financeiros internos exigem TOTP em produção. Recuperação manual exige confirmação de identidade fora da aplicação, ator autorizado, motivo e token único de 30 min. Mudança de senha ou MFA revoga demais famílias.

### RN-02-05

Só TA provisiona o primeiro administrador de um cliente ativo e habilitado para portal. Identidade interna ou existente usa convite com vínculo adicional, preservando seus contextos separados. Convites posteriores podem ser geridos pelo CA do próprio cliente.

## Telas

### TL-02-01

**Entrar** · `/entrar`

E-mail, senha e etapa TOTP quando exigida. Exibir erro genérico, link Recuperar acesso e indicador de envio.

Carregamento e acesso conteúdo estático ou acesso definido no texto da tela. Ações vinculadas [EP-02-01](#ep-02-01), [EP-02-03](#ep-02-03), [EP-02-05](#ep-02-05), [EP-02-06](#ep-02-06), [EP-02-07](#ep-02-07).

### TL-02-02

**Selecionar contexto** · `/conta/contextos`

Empresas e perfis acessíveis, portal e filial quando disponível. Se só houver um vínculo, sugerir entrada direta. Trocar contexto exige descartar dados em cache da aplicação.

Carregamento e acesso [EP-02-02](#ep-02-02). Ações vinculadas [EP-02-01](#ep-02-01), [EP-02-03](#ep-02-03), [EP-02-05](#ep-02-05), [EP-02-06](#ep-02-06), [EP-02-07](#ep-02-07).

### TL-02-03

**Minha conta e sessões** · `/conta`

Nome da sessão, horário, MFA, códigos de recuperação e troca de senha. Preferir encerramento de outras sessões com confirmação.

Carregamento e acesso [EP-02-04](#ep-02-04). Ações vinculadas [EP-02-01](#ep-02-01), [EP-02-03](#ep-02-03), [EP-02-05](#ep-02-05), [EP-02-06](#ep-02-06), [EP-02-07](#ep-02-07), [EP-02-20](#ep-02-20), [EP-02-21](#ep-02-21), [EP-02-22](#ep-02-22), [EP-02-23](#ep-02-23), [EP-02-24](#ep-02-24), [EP-02-25](#ep-02-25).

### TL-02-04

**Usuários internos** · `/admin/acessos/usuarios`

Tabela nome, e-mail, vínculo, perfil, filiais, status. Pesquisar por nome/e-mail e filtrar status. Abrir painel de vínculo, convidar, revogar e emitir recuperação manual. Motivo obrigatório na revogação e recuperação.

Carregamento e acesso [EP-02-08](#ep-02-08), [EP-02-09](#ep-02-09), [EP-02-30](#ep-02-30). Ações vinculadas [EP-02-10](#ep-02-10), [EP-02-11](#ep-02-11), [EP-02-14](#ep-02-14), [EP-02-19](#ep-02-19), [EP-02-28](#ep-02-28), [EP-02-26](#ep-02-26).

### TL-02-05

**Perfis internos** · `/admin/acessos/perfis`

Lista de perfis-base e personalizados. Editor agrupado por módulo com capacidades, escopo e riscos. Impedir salvar delegação superior à do ator.

Carregamento e acesso [EP-02-12](#ep-02-12), [EP-02-13](#ep-02-13). Ações vinculadas [EP-02-10](#ep-02-10), [EP-02-11](#ep-02-11), [EP-02-14](#ep-02-14), [EP-02-19](#ep-02-19), [EP-02-28](#ep-02-28).

### TL-02-06

**Equipe do cliente** · `/cliente/equipe`

Tabela nome, e-mail, perfil, status. Convidar, trocar perfil, inativar e emitir recuperação no próprio cliente. Manter ao menos um administrador ativo quando houver portal habilitado.

Carregamento e acesso [EP-02-15](#ep-02-15), [EP-02-16](#ep-02-16), [EP-02-31](#ep-02-31), [EP-02-32](#ep-02-32). Ações vinculadas [EP-02-17](#ep-02-17), [EP-02-18](#ep-02-18), [EP-02-19](#ep-02-19), [EP-02-29](#ep-02-29), [EP-02-27](#ep-02-27).

### TL-02-07

**Aceitar convite** · `/convite`

Formulário com código, confirmação de vínculo existente ou cadastro com nome e senha. Código enviado por corpo POST.

Carregamento e acesso conteúdo estático ou acesso definido no texto da tela. Ações vinculadas [EP-02-10](#ep-02-10), [EP-02-11](#ep-02-11), [EP-02-14](#ep-02-14), [EP-02-17](#ep-02-17), [EP-02-18](#ep-02-18), [EP-02-19](#ep-02-19), [EP-02-28](#ep-02-28), [EP-02-29](#ep-02-29), [EP-02-34](#ep-02-34), [EP-02-35](#ep-02-35).

### TL-02-08

**Recuperar acesso** · `/recuperar-acesso`

Etapa de solicitar por e-mail e etapa de aplicar código e nova senha. Repetição da senha é apenas validação local.

Carregamento e acesso conteúdo estático ou acesso definido no texto da tela. Ações vinculadas [EP-02-20](#ep-02-20), [EP-02-21](#ep-02-21), [EP-02-22](#ep-02-22), [EP-02-23](#ep-02-23), [EP-02-24](#ep-02-24), [EP-02-25](#ep-02-25).

### TL-02-09

**Acesso inicial do cliente** · `/admin/cadastros/clientes/:id/acesso`

Aba acessada no cadastro do cliente. Exibe administrador inicial ou estado do convite, permite emitir, reenviar com novo código após revogação e cancelar convite pendente. Identifica empresa e cliente antes de confirmar.

Carregamento e acesso [EP-02-33](#ep-02-33). Ações vinculadas [EP-02-19](#ep-02-19), [EP-02-34](#ep-02-34), [EP-02-35](#ep-02-35).

## Contratos do módulo

Aplicam-se a [convenção de tipos, status e erros](../fundacao/api.md) e a [matriz de acesso](../fundacao/permissoes.md).

### EP-02-01

`POST /api/v1/auth/login` · `acesso.login` · PU

Entrada `email:email, password:str, mfaCode?:str`. Resposta `AuthResult`.

### EP-02-02

`GET /api/v1/auth/contextos` · `acesso.contexts` · SE

Entrada `—`. Resposta `Context[]`.

### EP-02-03

`POST /api/v1/auth/contexto` · `acesso.select` · SE

Entrada `membershipId:id, branchId?:id`. Resposta `AuthResult`.

### EP-02-04

`GET /api/v1/auth/sessao` · `acesso.session` · SE

Entrada `—`. Resposta `SessionView`.

### EP-02-05

`POST /api/v1/auth/refresh` · `acesso.refresh` · PU

Entrada `cookie de refresh e CSRF`. Resposta `AuthResult`.

### EP-02-06

`POST /api/v1/auth/logout` · `acesso.logout` · SE

Entrada `cookie de refresh e CSRF; corpo vazio`. Resposta `204`.

### EP-02-07

`POST /api/v1/auth/sessoes/{id}/revogar` · `acesso.revoke-session` · SE

Entrada `reason:str`. Resposta `204`.

### EP-02-08

`GET /api/v1/admin/usuarios` · `acesso.read` · TA,AU

Entrada `Q; status, roleId, branchId`. Resposta `Page<MembershipView>`.

### EP-02-09

`GET /api/v1/admin/usuarios/{id}` · `acesso.read` · TA,AU

Entrada `—`. Resposta `MembershipView`.

### EP-02-10

`POST /api/v1/admin/convites` · `acesso.invite` · TA

Entrada `email:email, roleId:id, branchIds:id[], delivery:manual/smtp`. Resposta `InvitationView`.

### EP-02-11

`PATCH /api/v1/admin/usuarios/{id}` · `acesso.manage` · TA

Entrada `roleId:id, branchIds:id[], active:bool`. Resposta `MembershipView`.

### EP-02-12

`GET /api/v1/admin/perfis` · `acesso.read-roles` · TA,AU

Entrada `Q`. Resposta `Page<RoleView>`.

### EP-02-13

`GET /api/v1/admin/perfis/{id}` · `acesso.read-roles` · TA,AU

Entrada `—`. Resposta `RoleView`.

### EP-02-14

`PUT /api/v1/admin/perfis/{id}` · `acesso.manage-roles` · TA

Entrada `name:str, permissions:str[], active:bool`. Resposta `RoleView`.

### EP-02-15

`GET /api/v1/cliente/equipe` · `acesso.read-team` · CA

Entrada `Q; status`. Resposta `Page<MembershipView>`.

### EP-02-16

`GET /api/v1/cliente/equipe/{id}` · `acesso.read-team` · CA

Entrada `—`. Resposta `MembershipView`.

### EP-02-17

`POST /api/v1/cliente/equipe/convites` · `acesso.invite-team` · CA

Entrada `email:email, roleId:id, delivery:manual/smtp`. Resposta `InvitationView`.

### EP-02-18

`PATCH /api/v1/cliente/equipe/{id}` · `acesso.manage-team` · CA

Entrada `roleId:id, active:bool`. Resposta `MembershipView`.

### EP-02-19

`POST /api/v1/auth/convites/aceitar` · `acesso.accept` · PU

Entrada `code:str, name?:str, password?:str; bearer se conta já existe`. Resposta `204`.

### EP-02-20

`POST /api/v1/auth/senhas/solicitar` · `acesso.request-reset` · PU

Entrada `email:email`. Resposta `202 sem corpo`.

### EP-02-21

`POST /api/v1/auth/senhas/redefinir` · `acesso.reset` · PU

Entrada `code:str, newPassword:str`. Resposta `204`.

### EP-02-22

`POST /api/v1/auth/senhas/alterar` · `acesso.change-password` · SE

Entrada `currentPassword:str, newPassword:str`. Resposta `204`.

### EP-02-23

`POST /api/v1/auth/mfa/preparar` · `acesso.mfa-setup` · SE

Entrada `password:str`. Resposta `{ provisioningUri:str, expiresAt:ts }`.

### EP-02-24

`POST /api/v1/auth/mfa/ativar` · `acesso.mfa-enable` · SE

Entrada `code:str`. Resposta `{ recoveryCodes:str[] }`.

### EP-02-25

`POST /api/v1/auth/mfa/desativar` · `acesso.mfa-disable` · SE

Entrada `password:str, code:str`. Resposta `204`.

### EP-02-26

`POST /api/v1/admin/usuarios/{id}/recuperacao` · `acesso.manual-reset` · TA

Entrada `reason:str`. Resposta `{ code:str, expiresAt:ts }`.

### EP-02-27

`POST /api/v1/cliente/equipe/{id}/recuperacao` · `acesso.manual-reset-team` · CA

Entrada `reason:str`. Resposta `{ code:str, expiresAt:ts }`.

### EP-02-28

`POST /api/v1/admin/convites/{id}/revogar` · `acesso.invite` · TA

Entrada `reason:str`. Resposta `204`.

### EP-02-29

`POST /api/v1/cliente/equipe/convites/{id}/revogar` · `acesso.invite-team` · CA

Entrada `reason:str`. Resposta `204`.

### EP-02-30

`GET /api/v1/admin/convites` · `acesso.invite` · TA

Entrada `Q; status`. Resposta `Page<InvitationView>`.

### EP-02-31

`GET /api/v1/cliente/equipe/convites` · `acesso.invite-team` · CA

Entrada `Q; status`. Resposta `Page<InvitationView>`.

### EP-02-32

`GET /api/v1/cliente/equipe/perfis` · `acesso.read-team` · CA

Entrada `—`. Resposta `RoleView[]`.

### EP-02-33

`GET /api/v1/admin/clientes/{id}/convites-de-acesso` · `acesso.provision-client` · TA

Entrada `Q`. Resposta `Page<InvitationView>`.

### EP-02-34

`POST /api/v1/admin/clientes/{id}/convites-de-acesso` · `acesso.provision-client` · TA

Entrada `email:email, delivery:manual/smtp`. Resposta `201 InvitationView`.

### EP-02-35

`POST /api/v1/admin/clientes/{id}/convites-de-acesso/{inviteId}/revogar` · `acesso.provision-client` · TA

Entrada `reason:str`. Resposta `204`.

## Dicionário de dados

Tipos, metadados e restrições comuns no [modelo de dados](../fundacao/dados.md).

### iam.user_account

Escopo identidade global restrita. Campos `emailNorm:email, name:str, passwordHash:secret, totpSecret?:secret, recoveryHashes:digest[], active:bool`.

UQ emailNorm. O contexto é resolvido pelo serviço restrito de identidade.

### iam.role

Escopo T; clientId nulo interno. Campos `clientId?:@org.client, name:str, realm:admin/client, permissions:str[], active:bool, builtIn:bool`.

UQ por tenant, realm e nome normalizado considerando nulo. Perfis-base do cliente são modelos fixos no tenant.

### iam.membership

Escopo T/C por realm. Campos `accountId:@iam.user_account, roleId:@iam.role, clientId?:@org.client, branchIds?:id[], active:bool, authRevision:i64`.

UQ tenant, conta e cliente com nulos iguais. branchIds referem org.branch por tabela de vínculo com FK composta. Nulo apenas para alcance global explicitamente concedido.

### iam.session

Escopo identidade restrita. Campos `accountId:@iam.user_account, membershipId?:@iam.membership, branchId?:@org.branch, familyId:id, refreshHash:digest, rotatedAt?:ts, expiresAt:ts, revokedAt?:ts, authRevision:i64, lastSeenAt:ts`.

UQ refreshHash. Revogação por familyId. Claims não substituem vínculo ativo.

### iam.challenge

Escopo identidade restrita. Campos `accountId?:@iam.user_account, tenantId?:@org.tenant, roleId?:@iam.role, clientId?:@org.client, branchIds?:id[], emailNorm?:email, kind:invite/reset/mfa, tokenHash:digest, protectedPayload?:secret, expiresAt:ts, consumedAt?:ts, revokedAt?:ts`.

UQ kind e tokenHash. Convites não conferem direito até consumo.

## Estados e transições

Cada seta representa um comando do módulo, com os efeitos descritos nas regras. Estado inicial à esquerda quando aplicável.

- Convite pendente → aceito ou expirado ou revogado. Vínculo ativo ↔ inativo. Sessão aberta → rotacionada → revogada ou expirada.

## Detalhes operacionais

Criar perfil por PUT com UUID proposto pelo cliente e If-None-Match: *. Editar via If-Match. Alterar perfil-base é proibido. Fluxo de login em fase restrita de MFA pode chamar preparação e ativação após validar senha, sem leitura de empresas até concluir.

Gerar recuperação manual ou administrar membros não concede acesso à conta pessoal. Confirmação de e-mail em cadastro por convite decorre do repasse de código ao destinatário verificado. Em convites manuais concorrentes para mesmo vínculo, manter apenas convite ativo mais recente. Perfis de privacidade e financeiros exigem MFA antes de ativar acesso produtivo.
