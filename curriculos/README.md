# A.M RH

Sistema interno do RH para acompanhar currículos e candidatos, do primeiro contato na recepção até a admissão. Roda na rede da empresa, sem acesso externo.
Angular 22 com Bootstrap 5.3 nas telas, API em ASP.NET Core (.NET 10) e SQL Server. O sistema começa vazio: não há candidatos nem usuários de exemplo.

## Para que serve

A recepção cadastra o currículo e envia para a triagem. O RH avalia, marca entrevistas, registra o resultado, decide e, se for o caso, registra a admissão.
Quem não segue adiante fica com o motivo registrado, e o sistema avisa quando passa o prazo de guarda dos dados pessoais. Tudo o que muda fica no histórico, visível ao administrador.

    Novo -> Triagem -> Entrevista agendada -> Entrevistado -> Aprovado -> Admitido
                  \__ saídas: Não admitido, Desistiu, Possíveis candidatos

## Como o sistema é montado

    navegador (Angular)  ->  IIS  ->  API ASP.NET Core  ->  SQL Server
                                          |
                                          +->  pasta de dados (currículos, chaves do login)

1. A pessoa abre `https://rh.empresa.local`. O IIS entrega as telas (arquivos prontos em `api/wwwroot`).
2. As telas conversam com a API por pedidos JSON em `/api/...`. Cada pedido atravessa uma fila de proteções (erro, cabeçalhos, HTTPS, quem é o usuário, limite de pedidos, cabeçalho anti-falsificação, permissão da rota).
3. A rota chama as regras de negócio (`Dominio/`), que decidem se a operação é permitida. As regras não conhecem o banco.
4. O banco (`Dados/SqlBanco.cs`) grava em uma transação e devolve o resultado. Os currículos ficam em disco, fora do site, com nome gerado pelo sistema.
5. A tela guarda o resultado em um estado compartilhado (`core/store.ts`) e todas as telas que o usam se atualizam.

Cada operação de alteração segue o mesmo padrão, "ler, alterar e gravar": o banco lê o candidato com trava, entrega ao código uma função que faz a mudança e,
se a função recusar, nada é gravado. Isso, somado ao número de versão de cada cadastro, impede que duas pessoas apaguem o trabalho uma da outra.

### Onde fica cada coisa

API (`api/`), tudo no namespace `Api`:

    Program.cs        liga as peças e define a ordem dos filtros
    Endpoints/        as rotas: Candidatos.cs (candidatos, entrevistas, arquivos), Conta.cs (login, senha, usuários), Pulso.cs (quem está com a ficha aberta)
    Dominio/          regras e modelos, sem acesso a banco: Fluxo.cs (passo a passo), Candidato.cs, Usuario.cs, Listas.cs, Datas.cs
    Dados/            acesso ao banco e aos arquivos: IBanco.cs (o contrato), SqlBanco.cs (SQL Server), Arquivos.cs
    Seguranca/        sessão, limite de pedidos, cabeçalhos, tratamento de erro
    Comandos/         verificar-banco e criar-admin

Telas (`web/src/app/`), um componente por pasta, com `.ts` e `.html`:

    core/store.ts     dados, chamadas à API e funções comuns (a única peça compartilhada por todas as telas)
    pages/            uma pasta por tela: login, today (Hoje), candidates, agenda, users
    components/       peças reutilizadas: nav, dossier (passo a passo do candidato), profile-sheet (cadastro em passos),
                      status-dialog, interview-dialog, password-dialog, presence, modal
    app.ts, app.html  casca da aplicação; app.routes.ts lista as telas

Os estilos ficam em `web/src/styles.css`, comuns a todas as telas.

Onde mexer: regra do passo a passo ou permissão em `Dominio/Fluxo.cs` e `Endpoints/`; texto ou aparência de uma tela na pasta dela; nova coluna de candidato em
`banco/02` (mais um script novo), `Dados/SqlBanco.cs`, `Dominio/Candidato.cs` e `core/store.ts`.

Os comentários do código explicam a regra de negócio de cada trecho e, nos pontos em que a sintaxe do C# ou do Angular não é óbvia, o recurso usado.

## Perfis

| O que faz | Recepcionista | RH | Administrador |
|---|---|---|---|
| Cadastrar currículo e enviar para triagem | Sim | Sim | Sim |
| Consultar candidatos | Só em Novo e Triagem, sem entrevistas, motivos e observações | Todos | Todos |
| Editar dados, trocar arquivo | Não | Sim | Sim |
| Entrevistas, decisão, admissão, encerrar e reabrir | Não | Sim | Sim |
| Reabrir candidato já admitido, excluir, ver histórico, gerenciar usuários | Não | Não | Sim |

A recepção pode anexar o arquivo somente em um cadastro ainda não enviado e sem arquivo. Para corrigir um dado depois de salvo, ela pede ao RH.
As permissões valem na API: uma chamada direta de quem não pode recebe 403.

## Passo a passo do candidato

Um passo só libera quando o anterior foi feito. A tela e a API aplicam a mesma regra, e um pedido fora de ordem recebe 409 com a explicação.

| Passo | Como libera o próximo |
|---|---|
| 1. Cadastro | Currículo anexado e Enviar para triagem |
| 2. Triagem | Agendar entrevista |
| 3. Entrevista | Ao menos uma entrevista realizada (aprovado ou reprovado) e nenhuma aguardando resultado |
| 4. Decisão | Aprovar candidato |
| 5. Admissão | Confirmar admissão |

- Um cadastro novo é preenchido em quatro passos: Currículo, Contato, Vaga e perfil, Conferir. O arquivo é obrigatório.
- Registrar ou alterar o resultado de uma entrevista move o cadastro sozinho entre "Entrevista agendada" e "Entrevistado".
- Não admitir, Desistiu e Possível candidato valem a partir da triagem. "Não admitido" exige o motivo (e, no motivo "Outro", uma observação). Reabrir volta para a triagem,
  ou para a entrevista se ainda houver uma sem resultado.
- Depois da aprovação, o resultado das entrevistas não muda; as observações podem ser editadas.
- Enviar para triagem, reabrir um cadastro encerrado, aprovar e registrar a admissão pedem confirmação. Reabrir um cadastro já admitido é só do administrador e exige um
  motivo de 5 a 200 caracteres, que fica no histórico.

### Cargos pretendidos

O candidato marca as áreas em que se encaixa (Auxiliar de Produção, Estágio, Manutenção, Qualidade, Auxiliar Administrativo, Financeiro, Contabilidade, Ferramentaria,
Expedição, Logística, Operador de Máquina, T.I, Comercial, Atendimento, SST, PCP e Gestão). Pelo menos uma caixinha é obrigatória. Na lista de candidatos, o filtro por cargo mostra
quem tem qualquer um dos cargos marcados, e cada pessoa aparece com todas as suas áreas.

A lista fica no banco e cresce com SQL, sem recompilar. No SSMS, no banco `AMRH`:

    INSERT INTO dbo.Cargos (Nome, Ordem) VALUES (N'Nova área', 180);     -- adicionar (a tela atualiza com F5)
    UPDATE dbo.Cargos SET Ativo = 0 WHERE Nome = N'Estágio';             -- esconder sem perder o histórico
    UPDATE dbo.Cargos SET Nome = N'Novo nome' WHERE Nome = N'Antigo';    -- renomear para todos de uma vez

Não apague cargos já usados: desative. Quem já tem um cargo desativado continua com ele marcado.
O script `07_cargos.sql` também converte o cargo que era digitado antes das caixinhas: o que bate com a lista (sem diferenciar acento ou maiúscula) vira caixinha marcada, e
o que não bate fica visível como "digitado antes" até o RH marcar as caixinhas.

### Prazo de guarda dos dados

Cadastro encerrado ganha uma data de revisão: 6 meses depois do encerramento, ou 12 meses depois da autorização quando é "Possível candidato" e a pessoa autorizou guardar o currículo.
Passada a data, o candidato aparece em "Hoje" para o RH revisar ou excluir. O sistema só avisa; não exclui sozinho.

## Duas pessoas ao mesmo tempo

- Várias pessoas usam o sistema juntas. Quem salva sobre uma versão antiga recebe "Outra pessoa alterou este cadastro" (409) e recarrega.
- Cada tela envia um pulso a cada 15 segundos (`POST /api/pulse`, e também ao voltar para a janela ou ao fechar a aba). O pulso diz qual ficha está aberta e devolve o nome de quem mais
  está com a mesma ficha aberta e um número que muda quando alguém altera algo. A tela só recarrega as listas e a tela Hoje quando esse número mudou, e espera se houver uma janela de edição aberta.
- O aviso "fulano está com esta ficha aberta" só informa; não impede ninguém de editar. Quem some do pulso por 90 segundos (seis batidas) deixa de aparecer.
- Tudo isso fica na memória do servidor (`api/Endpoints/Pulso.cs`), sem tabela. Reiniciar o site zera os avisos e as telas recarregam uma vez. Presume um único servidor.
- Mudanças feitas direto no banco (por exemplo, apagar uma linha no SSMS) não passam pela API e não mudam o número do pulso: as telas só mostram a mudança ao recarregar a página (F5).

## Banco de dados

Tabelas principais: `Candidatos` (dados, situação, arquivo), `Entrevistas`, `Historico` (quem fez o quê, só o administrador vê), `Usuarios`, `Auditoria` (logins, recusas, mudanças de usuários e exclusões),
`Cargos` e `CandidatoCargos` (as caixinhas), e as listas `Escolaridades`, `Origens`, `MotivosNaoAdmissao` e `TiposEntrevista`.
As regras mais importantes também estão no banco (CHECK e chaves estrangeiras), de modo que um erro da aplicação ou um comando direto não grava valor fora do permitido.

| Script | Quando executar |
|---|---|
| `01_criar_banco.sql` | instalação nova: cria o banco `AMRH` |
| `02_criar_tabelas.sql` | instalação nova: cria as tabelas |
| `03_dados_iniciais.sql` | instalação nova: preenche as listas. Para acrescentar uma opção, inclua a linha e execute de novo |
| `07_cargos.sql` | instalação nova e atualização: cargos em caixinhas, conversão do texto antigo e permissões |
| `04_permissoes_iis.sql` | só no servidor: papel mínimo para a conta do IIS |
| `05_conferir.sql` | opcional: contagem de registros e últimos acessos |
| `06_perfil_recepcionista.sql` | só em banco criado antes do perfil Recepcionista |

Todos podem ser executados mais de uma vez. Não renomeie o motivo "Outro": o sistema depende dele. Situações e resultados de entrevista têm regra no código e não são editáveis por script.

## Rodar na sua máquina

### 1. O que precisa

- SQL Server Express em execução. No PowerShell: `Get-Service -DisplayName "SQL Server (*"`. O nome entre parênteses é a instância. O projeto vem configurado para `localhost\SQLEXPRESS`.
- SDK do .NET 10 (`dotnet --list-sdks` deve mostrar uma versão 10).
- Internet na primeira execução, para baixar do nuget.org o conector `Microsoft.Data.SqlClient`.
- Node.js só é necessário para alterar as telas.

Instância com outro nome (por exemplo `MSSQLEXPRESS`): altere `Server=...` em `api/appsettings.json`. No arquivo JSON a barra é dupla: `localhost\\MSSQLEXPRESS`.

### 2. Criar o banco

No SQL Server Management Studio, conecte em `localhost\SQLEXPRESS` com Autenticação do Windows (se aparecer erro de certificado, marque "Confiar no certificado do servidor").
Abra e execute (F5), nesta ordem: `01_criar_banco.sql`, `02_criar_tabelas.sql`, `03_dados_iniciais.sql` e `07_cargos.sql`. O `05_conferir.sql` é opcional.

### 3. Conferir, criar o administrador e abrir

No PowerShell, dentro da pasta do projeto, um comando de cada vez:

    dotnet run --project api -- verificar-banco
    dotnet run --project api -- criar-admin
    dotnet run --project api

`verificar-banco` grava, lê, altera e apaga dados temporários para provar que tudo funciona no seu banco. Deve terminar com "Tudo certo". Os registros temporários são removidos
(ficam apenas linhas na tabela `Auditoria`).

Abra http://localhost:5039 e entre com o administrador criado. Em Usuários, crie os acessos do RH e da recepção: o sistema mostra uma senha temporária, trocada no primeiro acesso.
Os arquivos anexados ficam em `api/App_Data`.

## Publicar no servidor da empresa (IIS)

Esta seção leva do servidor vazio até o A.M RH funcionando em `https://rh.empresa.local`. O A.M EPI é outro sistema, com outro banco,
outro site no IIS e outro endereço (`epi.empresa.local`). Os dois podem ficar no mesmo servidor sem se misturar, porque o IIS separa os sites pelo nome
digitado no navegador. Troque os valores entre `<` e `>` pelos da sua empresa. Os exemplos usam `empresa.local` como domínio interno,
`C:\Sites` para o código e `D:\Dados` para os arquivos enviados.

| O que | A.M RH | A.M EPI |
|---|---|---|
| Endereço (DNS) | `rh.empresa.local` | `epi.empresa.local` |
| Site e pool no IIS | `AMRH` | `AMEPI` |
| Pasta do código | `C:\Sites\AMRH` | `C:\Sites\AMEPI` |
| Pasta dos arquivos | `D:\Dados\AMRH` | `D:\Dados\AMEPI` |
| Banco de dados | `AMRH` | `AMEPI` |
| Conta do pool no SQL Server | `IIS APPPOOL\AMRH` | `IIS APPPOOL\AMEPI` |

### 1. Preparar o servidor (uma vez para os dois sistemas)

1. Instale o IIS. No Windows Server, no PowerShell como administrador:

       Install-WindowsFeature Web-Server, Web-Mgmt-Console -IncludeManagementTools

2. Instale o **ASP.NET Core Hosting Bundle 10** (baixe em dotnet.microsoft.com, na página de downloads do .NET 10, em "Hosting Bundle").
   Instale depois do IIS e, ao terminar, rode `iisreset`. Para conferir: `dotnet --list-runtimes` deve listar `Microsoft.AspNetCore.App 10.`.
3. Instale o SQL Server (a edição Express serve) e o SQL Server Management Studio (SSMS). Os dois sistemas usam a mesma instância, cada um com o seu banco.
4. Libere a porta 443 no firewall do Windows do servidor, se ainda não estiver liberada.

### 2. Criar o endereço (DNS)

Cada sistema precisa de um nome próprio apontando para o servidor. Peça ao responsável pelo DNS da empresa, ou crie no servidor DNS (PowerShell no servidor DNS):

    Add-DnsServerResourceRecordA -ZoneName "<empresa.local>" -Name "rh" -IPv4Address "<IP do servidor>"
    Add-DnsServerResourceRecordA -ZoneName "<empresa.local>" -Name "epi" -IPv4Address "<IP do servidor>"

Os dois nomes apontam para o mesmo IP. Se o servidor já tem um nome no DNS, dá para usar registro CNAME em vez de A
(`Add-DnsServerResourceRecordCName ... -HostNameAlias "<servidor>.<empresa.local>"`). Num computador da rede, confira com
`nslookup rh.empresa.local` (deve mostrar o IP do servidor). Se o nome ainda não responde, rode `ipconfig /flushdns` nesse computador.
Para um teste rápido sem DNS, acrescente a linha `<IP do servidor>  rh.empresa.local` ao arquivo `C:\Windows\System32\drivers\etc\hosts` do computador de teste.

### 3. Certificado HTTPS

O sistema exige HTTPS: o cookie de login só trafega por conexão segura, então sem certificado o login não funciona.

1. Gere o certificado com a autoridade certificadora interna da empresa. No IIS Manager, clique no servidor, abra **Certificados do Servidor**
   e escolha **Criar Certificado de Domínio**, com o nome comum `rh.empresa.local`. Faça o mesmo para `epi.empresa.local`, ou peça um único certificado que
   liste os dois nomes (campo SAN) ou um certificado curinga `*.<empresa.local>`.
2. Computadores do domínio já confiam na autoridade interna. Em computador fora do domínio, instale o certificado raiz da empresa, senão o navegador avisa que a conexão não é segura.
3. Não use certificado autoassinado em produção: cada computador teria de aceitá-lo manualmente.

### 4. Banco de dados

No SSMS, conectado ao servidor com a conta de administrador do SQL Server, execute os scripts da pasta `banco`:

| Ordem | Script | O que faz |
|---|---|---|
| 1 | `01_criar_banco.sql` | cria o banco `AMRH` |
| 2 | `02_criar_tabelas.sql` | cria as tabelas |
| 3 | `03_dados_iniciais.sql` | preenche as listas (escolaridade, origem, motivos, tipos de entrevista) |
| 4 | `07_cargos.sql` | cria a lista de cargos (as caixinhas) e a ligação com os candidatos |
| 5 | `04_permissoes_iis.sql` | cria o papel da aplicação e dá acesso à conta do pool |

Banco que já existia antes do perfil Recepcionista: execute também `06_perfil_recepcionista.sql`.

O script `04_permissoes_iis.sql` cria o papel `amrh_aplicacao` com o mínimo necessário (ler as listas, gravar os cadastros, só incluir na auditoria) e dá esse papel
à conta do pool. Antes de executar, confira a linha `DECLARE @conta sysname = N'IIS APPPOOL\AMRH';`:

- SQL Server e IIS na mesma máquina: deixe `IIS APPPOOL\AMRH` (o nome do pool que você vai criar no passo 5).
- SQL Server em outra máquina: o pool precisa de uma conta de domínio. Use `<DOMINIO>\<conta_do_pool>` (e configure essa conta como identidade do pool),
  ou `<DOMINIO>\<SERVIDORWEB>$` (a conta do computador, quando o pool usa NetworkService).

### 5. Criar a pasta, o pool e o site no IIS

No PowerShell como administrador (o módulo `WebAdministration` vem com o IIS):

    Import-Module WebAdministration

    # Pastas: uma para o código e outra, fora do site, para os arquivos enviados.
    New-Item -ItemType Directory -Force "C:\Sites\AMRH", "D:\Dados\AMRH"

    # Pool sem código gerenciado (o .NET é carregado pelo Hosting Bundle).
    New-WebAppPool -Name "AMRH"
    Set-ItemProperty "IIS:\AppPools\AMRH" -Name managedRuntimeVersion -Value ""

    # Site com o nome DNS no binding. O site fica na raiz do endereço, nunca em subpasta.
    New-Website -Name "AMRH" -PhysicalPath "C:\Sites\AMRH" -ApplicationPool "AMRH" -HostHeader "rh.empresa.local" -Port 80

    # HTTPS com SNI (permite dois sites na porta 443 do mesmo IP, cada um com o seu certificado).
    New-WebBinding -Name "AMRH" -Protocol https -Port 443 -HostHeader "rh.empresa.local" -SslFlags 1
    $cert = Get-ChildItem Cert:\LocalMachine\My | Where-Object { $_.Subject -like "*rh.empresa.local*" -or $_.DnsNameList.Unicode -contains "rh.empresa.local" } | Select-Object -First 1
    (Get-WebBinding -Name "AMRH" -Protocol https).AddSslCertificate($cert.Thumbprint, "My")

    # Permissões: o pool lê o código e grava na pasta de dados.
    icacls "C:\Sites\AMRH" /grant "IIS AppPool\AMRH:(OI)(CI)RX"
    icacls "D:\Dados\AMRH" /grant "IIS AppPool\AMRH:(OI)(CI)M"

Se preferir a interface: no IIS Manager, **Pools de Aplicativos > Adicionar** (nome `AMRH`, versão do .NET CLR **Sem Código Gerenciado**),
depois **Sites > Adicionar Site** (nome `AMRH`, o pool criado, a pasta `C:\Sites\AMRH`, tipo `https`, nome do host `rh.empresa.local`, o certificado e
**Exigir Indicação de Nome de Servidor**). Mantenha também um binding `http` na porta 80 com o mesmo nome de host: ele só serve para redirecionar quem digitar `http://`.

### 6. Publicar o código

Na máquina de desenvolvimento (ou onde estiver o projeto), na pasta do projeto:

    dotnet publish api -c Release -o publicar

A pasta `publicar` contém a API e as telas já compiladas (`wwwroot`). Copie o conteúdo para `C:\Sites\AMRH` no servidor.
O `publish` gera o `web.config` que liga o IIS ao .NET; não precisa editá-lo.

### 7. Configurar o site

Na pasta `C:\Sites\AMRH`, crie o arquivo `appsettings.Production.json`. Ele não existe no projeto, então as próximas publicações não o sobrescrevem:

    {
      "ConnectionStrings": {
        "AMRH": "Server=<servidor>\\<instancia>;Database=AMRH;Integrated Security=True;Encrypt=True;TrustServerCertificate=True"
      },
      "Dados": { "Pasta": "D:\\Dados\\AMRH" },
      "AllowedHosts": "rh.empresa.local"
    }

- `Server`: nome do servidor e da instância (por exemplo `localhost\\SQLEXPRESS`). Dentro do JSON a barra é dupla.
- `Dados:Pasta`: a pasta criada no passo 5, fora do site, para que trocar a versão do código nunca apague os arquivos enviados.
- `AllowedHosts`: o nome que será digitado no navegador. Para aceitar mais de um (por exemplo o nome curto e o completo), separe com `;`.
- Se o SQL Server tiver certificado válido, troque `TrustServerCertificate=True` por `False`.
- Se a empresa exigir login SQL em vez de autenticação do Windows, não grave a senha no arquivo: defina a variável de ambiente `ConnectionStrings__AMRH` no servidor.

### 8. Criar o administrador e abrir

No PowerShell, dentro de `C:\Sites\AMRH`, com uma conta que tenha acesso ao banco:

    dotnet Api.dll criar-admin

O comando pede o usuário e a senha do primeiro administrador. Depois abra `https://rh.empresa.local`, entre e, em **Usuários**, crie os demais acessos.
O sistema mostra uma senha temporária para cada pessoa, e ela escolhe a definitiva no primeiro acesso.

### 9. Conferir se está tudo certo

- `https://rh.empresa.local` mostra a tela de login, sem aviso de certificado.
- `https://rh.empresa.local/api/me` responde `{"erro":...}` com código 401: a API está viva e pedindo login.
- Entre, abra uma tela e saia. Em outro computador da rede, repita.
- Dentro do servidor, `dotnet Api.dll verificar-banco` grava, lê e apaga dados temporários para provar que o banco funciona. Deve terminar com "Tudo certo".
- Se o site mostrar erro 500.30 ou 502, abra o **Visualizador de Eventos > Log do Windows > Aplicativo**. Para um log mais detalhado, no `web.config` troque
  `stdoutLogEnabled="false"` por `"true"`, crie a pasta `logs` dentro do site com permissão de gravação para o pool, reproduza o erro, leia o arquivo e volte para `"false"`.

### Atualizar uma versão

1. Faça o backup do banco e da pasta de dados (seção Backup).
2. Crie um arquivo vazio `app_offline.htm` na pasta do site. O IIS para o aplicativo e mostra essa página a quem acessar.
3. Execute no SSMS os scripts novos da pasta `banco`, se a versão trouxer algum. Eles podem ser repetidos sem risco.
4. Publique de novo (`dotnet publish api -c Release -o publicar`) e copie o conteúdo para a pasta do site, sobrescrevendo. O `appsettings.Production.json` e a pasta de dados ficam como estão.
5. Apague o `app_offline.htm` e abra o sistema para conferir.

Para voltar à versão anterior, mantenha uma cópia da pasta `publicar` anterior e repita os passos 2, 4 e 5 com ela. Scripts SQL já executados continuam valendo.

## Backup e restauração

Guarde o banco e a pasta de dados juntos, porque um aponta para o outro (os currículos ficam na pasta, o caminho de cada um fica no banco). Uma cópia só do banco deixa cadastros apontando para arquivos que não existem.

    BACKUP DATABASE AMRH TO DISK = N'<D:\Backup\AMRH.bak>' WITH INIT, CHECKSUM;

O SQL Server Express não agenda tarefas. Use o Agendador de Tarefas do Windows para rodar todo dia, fora do horário de uso, um script PowerShell como este
(precisa do `sqlcmd`, que vem nas ferramentas de linha de comando do SQL Server):

    $dia = Get-Date -Format "yyyy-MM-dd"
    sqlcmd -S "<servidor>\<instancia>" -E -Q "BACKUP DATABASE AMRH TO DISK = N'D:\Backup\AMRH_$dia.bak' WITH INIT, CHECKSUM"
    robocopy "D:\Dados\AMRH" "D:\Backup\AMRH_dados_$dia" /E /NFL /NDL
    # Apaga cópias com mais de 30 dias.
    Get-ChildItem D:\Backup\AMRH* | Where-Object LastWriteTime -lt (Get-Date).AddDays(-30) | Remove-Item -Recurse -Force

Copie a pasta `D:\Backup` para outro computador ou unidade de rede: backup no mesmo disco não protege contra a perda do disco.

Para restaurar: crie o arquivo `app_offline.htm` no site, execute `RESTORE DATABASE AMRH FROM DISK = N'<arquivo.bak>' WITH REPLACE;`, copie a pasta de dados
da mesma data de volta para `D:\Dados\AMRH` e apague o `app_offline.htm`. Teste a restauração pelo menos uma vez, em outro banco, antes de precisar dela.

## Segurança

| Item | Como está |
|---|---|
| Senha do banco | Não existe: Autenticação do Windows. Nada secreto no código nem nas telas |
| Senhas dos usuários | Somente hash (PBKDF2); mínimo de 10 caracteres; temporária no primeiro acesso |
| Tentativas | 5 erros bloqueiam o usuário por 15 minutos; a resposta é a mesma exista o usuário ou não |
| Limite de pedidos | 300 por minuto por usuário; login e troca de senha, 10 por minuto por computador (ajustável em `Seguranca` no `appsettings`) |
| Sessão | Cookie `HttpOnly`, `SameSite=Strict`, somente HTTPS; 8 horas; sair, desativar ou redefinir senha encerra as sessões |
| Pedidos forjados | Alterações exigem o cabeçalho `X-AMRH` |
| SQL injection | Todos os valores vão como parâmetros |
| Perfis | Permissões e ordem dos passos conferidas na API, não só na tela |
| Arquivos | Até 10 MB, tipo conferido pelo conteúdo, nome gerado pelo sistema, entregues só com login |
| Registro | Tabela `Auditoria`: logins, recusas, mudanças de usuários e exclusões |
| Banco no IIS | A conta do pool não cria, altera nem apaga tabelas |
| Edição simultânea | Quem salvar sobre uma versão antiga dos dados ou de uma entrevista recebe um aviso |

## Problemas comuns

| Sintoma | O que conferir |
|---|---|
| "Não consegui acessar o banco" | Serviço do SQL Server iniciado e nome da instância no `appsettings` |
| "Cannot open database AMRH" | Scripts não executados, ou conta do pool sem permissão (script 04) |
| "Invalid object name 'dbo.Cargos'" ou "a lista de cargos está vazia" | Executar o script 07 |
| Erro ao criar usuário Recepcionista | Banco criado em versão anterior: executar o script 06 |
| "Há listas vazias" | Executar o script 03 |
| Login certo volta para a tela de login | Acesso por HTTP com `ExigirHttps` ligado, ou certificado não confiável |
| Erro "Bad Request - Invalid Hostname" | `AllowedHosts` sem o nome que foi digitado no navegador |
| O nome não abre em outros computadores | DNS (`nslookup rh.empresa.local`), firewall na porta 443 e binding com o nome de host correto |
| Esqueceu a senha do administrador | `criar-admin` com o mesmo usuário redefine e desbloqueia |
| Tela não mostra a mudança feita direto no banco | Recarregar a página (F5) |
| Erro no servidor | Visualizador de Eventos do Windows, log Aplicativo |

## Manutenção das telas

Precisa de Node.js 22.22.3 ou mais novo (ou 24.15+):

    cd web
    npm ci
    npx ng serve      (com a API rodando; abre em http://localhost:4200)
    npx ng build      (grava as telas em api/wwwroot)

Depois de `ng build`, publique de novo (seção "Atualizar uma versão").

## Testes

O teste automático usa um banco simulado (um arquivo JSON): cobre telas, regras, perfis, cargos, presença de outra pessoa, confirmações, conflito de versão e segurança, mas não o SQL.
O SQL é provado pelo comando `verificar-banco`, em um banco de verdade.

    dotnet build testes/Simulado
    pip install playwright && playwright install chromium
    python testes/e2e.py

## Ainda não tem

Tela para editar as listas (hoje, por SQL), busca e paginação no servidor (a lista carrega todos os candidatos; revisar acima de mil) e exclusão automática por prazo de guarda.
