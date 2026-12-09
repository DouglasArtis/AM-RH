"""Teste ponta a ponta: telas, regras e segurança.

Sobe a API com o BANCO SIMULADO (testes/Simulado), portanto NÃO testa o SQL Server;
para o banco real use o comando "verificar-banco".

    dotnet build testes/Simulado
    pip install playwright && playwright install chromium
    python testes/e2e.py
"""
import json, os, re, shutil, subprocess, tempfile, time, urllib.request
from datetime import date, timedelta
from pathlib import Path
from playwright.sync_api import sync_playwright, expect

ROOT = Path(__file__).resolve().parent.parent
DLL = ROOT / "testes/Simulado/bin/Debug/net10.0/Simulado.dll"
TMP = Path(tempfile.mkdtemp(prefix="amrh-teste-"))
SHOTS = Path(os.environ.get("SHOTS", TMP / "telas")); SHOTS.mkdir(parents=True, exist_ok=True)
CHROME = os.environ.get("CHROME")
DB = TMP / "banco.json"
ADMIN_PASSWORD, RH_PASSWORD, RH2_PASSWORD = "frase-longa-do-ti-2026", "cafe-com-pao-de-queijo", "outra-frase-bem-grande"
FRONT_PASSWORD = "bom-dia-na-portaria"
CSRF = {"X-AMRH": "1"}
ENV = {**os.environ, "BANCO_SIMULADO": str(DB), "Dados__Pasta": str(TMP / "dados")}


def api_process(port, environment, extra=None):
    command = ["dotnet", str(DLL), "--contentRoot", str(ROOT / "api"), "--urls", f"http://127.0.0.1:{port}"]
    log = open(TMP / f"api-{port}.log", "w")
    process = subprocess.Popen(command, env={**ENV, "ASPNETCORE_ENVIRONMENT": environment, **(extra or {})}, stdout=log, stderr=log)
    for _ in range(100):
        try:
            urllib.request.urlopen(f"http://127.0.0.1:{port}/theme.js", timeout=1); return process
        except OSError:
            time.sleep(0.2)
    process.kill(); raise RuntimeError((TMP / f"api-{port}.log").read_text())


def pdf(path, text):
    stream = f"BT /F1 12 Tf 50 750 Td ({text}) Tj ET"
    objects = ["<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
               "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>",
               f"<< /Length {len(stream)} >>\nstream\n{stream}\nendstream",
               "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"]
    out, offsets = "%PDF-1.4\n", []
    for i, o in enumerate(objects, 1):
        offsets.append(len(out)); out += f"{i} 0 obj\n{o}\nendobj\n"
    xref = len(out)
    out += f"xref\n0 6\n0000000000 65535 f \n" + "".join(f"{o:010} 00000 n \n" for o in offsets)
    out += f"trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF"
    open(path, "wb").write(out.encode("latin-1"))


def database():
    return json.loads(DB.read_text())


def sign_in(page, user, password):
    page.goto(URL)
    page.fill("[name=user]", user); page.fill("[name=password]", password)
    page.click("app-login button")


def sign_out(page):
    page.get_by_role("button", name="Sair").click(); expect(page.locator("app-login")).to_be_visible()


def stored_files():
    return list((TMP / "dados/curriculos").glob("*"))


# ---------- Primeiro administrador, pela linha de comando ----------
done = subprocess.run(["dotnet", str(DLL), "--contentRoot", str(ROOT / "api"), "criar-admin"], env=ENV, text=True,
                      input=f"admin\nSuporte TI\n{ADMIN_PASSWORD}\n{ADMIN_PASSWORD}\n", capture_output=True)
assert done.returncode == 0, done.stdout + done.stderr
assert ADMIN_PASSWORD not in DB.read_text()
check = subprocess.run(["dotnet", str(DLL), "--contentRoot", str(ROOT / "api"), "verificar-banco"], env=ENV, text=True, capture_output=True)
assert check.returncode == 0 and "Tudo certo" in check.stdout, check.stdout + check.stderr

URL = "http://127.0.0.1:5139"
server = api_process(5139, "Development", {"Seguranca__LimiteLoginPorMinuto": "60"})
production = None
try:
    with sync_playwright() as p:
        browser = p.chromium.launch(**({"executable_path": CHROME} if CHROME else {}))
        errors = []

        def window(**options):
            context = browser.new_context(**{"viewport": {"width": 1360, "height": 900}, "locale": "pt-BR", "color_scheme": "light", **options})
            page = context.new_page()
            page.on("pageerror", lambda e: errors.append(str(e)))
            # Respostas 4xx/5xx esperadas aparecem no console; violações da política de segurança também apareceriam aqui.
            page.on("console", lambda m: m.type == "error" and not re.search(r"status of [45]", m.text) and errors.append(m.text))
            return context, page

        context, page = window()
        api = context.request
        shot = lambda name: (page.wait_for_timeout(450), page.screenshot(path=f"{SHOTS}/{name}.png"))

        # ---------- Sem login ----------
        for path in ["/api/me", "/api/options", "/api/candidates", "/api/candidates/1/file", "/api/users"]:
            assert api.get(URL + path).status == 401, path
        assert api.post(f"{URL}/api/candidates", data={}, headers=CSRF).status == 401
        assert api.post(f"{URL}/api/login", data={"usuario": "admin", "senha": ADMIN_PASSWORD}).status == 403, "sem cabeçalho CSRF"
        home = api.get(URL + "/")
        assert "script-src 'self';" in home.headers["content-security-policy"], home.headers
        assert home.headers["x-content-type-options"] == "nosniff" and "server" not in home.headers
        assert api.get(f"{URL}/appsettings.json").status == 404, "configuração exposta"

        sign_in(page, "admin", "senha-errada-123")
        expect(page.get_by_role("alert")).to_contain_text("incorretos"); shot("login")
        unknown = api.post(f"{URL}/api/login", data={"usuario": "ninguem", "senha": "senha-errada-123"}, headers=CSRF).json()
        assert unknown["erro"] == page.get_by_role("alert").inner_text().strip(), "revela se o usuário existe"
        assert "ninguem" not in DB.read_text()

        # ---------- Primeiro uso: tudo vazio ----------
        sign_in(page, "admin", ADMIN_PASSWORD)
        expect(page.locator(".top")).to_be_visible()
        cookie = next(c for c in context.cookies() if c["name"] == "amrh")
        assert cookie["httpOnly"] and cookie["sameSite"] == "Strict", cookie
        assert page.evaluate("document.cookie") == ""
        shot("primeiro-uso-hoje")
        page.goto(URL + "/candidatos")
        expect(page.locator(".empty-note").first).to_contain_text("Nenhum currículo cadastrado ainda"); shot("primeiro-uso-candidatos")
        page.goto(URL + "/agenda"); expect(page.locator("h1")).to_be_visible(); shot("primeiro-uso-agenda")

        # ---------- Administrador cria os usuários ----------
        page.locator(".links a", has_text="Usuários").click()
        expect(page.locator(".accounts li")).to_have_count(1)

        def create_user(name, login):
            page.get_by_role("button", name="Novo usuário").click()
            page.fill("dialog [name=nome]", name); page.fill("dialog [name=login]", login)
            page.get_by_role("button", name="Criar usuário").click()
            secret = page.locator(".secret code").inner_text()
            assert len(secret) == 14 and secret not in DB.read_text()
            if login == "maria.rh": shot("senha-temporaria")
            page.get_by_role("button", name="Já anotei").click()
            return secret

        temporary = create_user("Maria do RH", "maria.rh")
        temporary2 = create_user("João do RH", "joao.rh")
        page.get_by_role("button", name="Novo usuário").click()
        page.fill("dialog [name=nome]", "Rita da Recepção"); page.fill("dialog [name=login]", "rita")
        page.locator(".chips label", has_text="Recepcionista").click()
        expect(page.locator("dialog")).to_contain_text("envia para triagem"); shot("usuario-recepcao")
        page.get_by_role("button", name="Criar usuário").click()
        temporary3 = page.locator(".secret code").inner_text(); page.get_by_role("button", name="Já anotei").click()
        expect(page.locator(".accounts li")).to_have_count(4); shot("usuarios")
        page.get_by_role("button", name="Novo usuário").click()
        page.fill("dialog [name=nome]", "Outra"); page.fill("dialog [name=login]", "MARIA.RH")
        page.get_by_role("button", name="Criar usuário").click()
        expect(page.locator("dialog [role=alert]")).to_contain_text("Já existe")
        page.fill("dialog [name=login]", "com espaço"); page.get_by_role("button", name="Criar usuário").click()
        expect(page.locator("dialog [role=alert]")).to_contain_text("letras sem acento")
        page.get_by_role("button", name="Cancelar").click()
        me = next(u for u in api.get(f"{URL}/api/users").json() if u["login"] == "admin")
        r = api.put(f"{URL}/api/users/{me['id']}", data={"nome": "Suporte TI", "perfil": "RH", "ativo": False}, headers=CSRF)
        assert r.status == 400, "administrador conseguiu se trancar"
        assert "senhaHash" not in api.get(f"{URL}/api/users").text()
        sign_out(page)

        # ---------- Recepcionista: cadastra em passos e envia para triagem ----------
        def first_access(temp, password):
            page.fill("[name=current]", temp); page.fill("[name=next]", password); page.fill("[name=repeat]", password)
            page.get_by_role("button", name="Salvar senha").click(); expect(page.locator(".top")).to_be_visible()

        def step(n):
            return page.locator(".flow > ol > li").nth(n - 1)

        def status_of(candidate_id):
            return next(c for c in database()["Candidatos"] if c["Id"] == candidate_id)["Status"]

        def move(candidate_id, status, **extra):
            return api.post(f"{URL}/api/candidates/{candidate_id}/status", data={"status": status, "autorizou": False, **extra}, headers=CSRF)

        def wizard(name, phone, role, send):
            page.locator(".top .new").click()
            dialog = page.locator("dialog")
            tabs = dialog.locator(".wizard button")
            expect(tabs).to_have_count(4)
            for n in (1, 2, 3): expect(tabs.nth(n)).to_be_disabled()
            dialog.get_by_role("button", name="Continuar").click()
            expect(dialog.get_by_role("alert")).to_contain_text("Anexe o currículo")
            page.set_input_files("dialog input[type=file]", file)
            expect(page.locator(".drop small")).to_contain_text("Texto lido")
            expect(tabs.nth(1)).to_be_enabled(); expect(tabs.nth(2)).to_be_disabled()
            if send: shot("passo-1-curriculo")
            dialog.get_by_role("button", name="Continuar").click()
            dialog.get_by_role("button", name="Continuar").click()
            expect(dialog.get_by_role("alert")).to_contain_text("nome e telefone")
            page.fill("[name=nome]", name); page.fill("[name=telefone]", phone); page.fill("[name=cidade]", "São José")
            if send: shot("passo-2-contato")
            page.press("[name=cidade]", "Enter")
            expect(page.locator(".chips")).to_be_visible()
            expect(tabs.nth(3)).to_be_disabled()
            # Sem marcar nenhum cargo não avança; marcar libera.
            dialog.get_by_role("button", name="Continuar").click()
            expect(dialog.get_by_role("alert")).to_contain_text("pelo menos um cargo")
            page.locator(".chips label", has_text=role).click(); page.locator(".chips label", has_text="SST").click()
            if send:
                shot("passo-3-vaga")
                page.keyboard.press("Escape"); expect(dialog).to_contain_text("Descartar")
                page.get_by_role("button", name="Continuar editando").click()
                # Voltar e apagar um campo obrigatório bloqueia os passos seguintes.
                dialog.get_by_role("button", name="Voltar").click(); page.fill("[name=nome]", ""); expect(tabs.nth(2)).to_be_disabled()
                page.fill("[name=nome]", name); dialog.get_by_role("button", name="Continuar").click()
                expect(page.locator(".chips input:checked")).to_have_count(2)
            dialog.get_by_role("button", name="Continuar").click()
            expect(page.locator(".review")).to_contain_text(phone)
            if send: shot("passo-4-conferir")
            dialog.get_by_role("button", name="Salvar e enviar para triagem" if send else "Salvar sem enviar").click()
            expect(page.locator("dialog")).to_have_count(0)
            expect(page.locator(".person h2")).to_have_text(name)
            return int(page.url.rsplit("/", 1)[1])

        file = str(TMP / "teste.pdf"); pdf(file, "Soldador MIG com experiencia em caldeiraria")
        sign_in(page, "rita", temporary3)
        expect(page.locator("h1")).to_have_text("Crie sua senha"); first_access(temporary3, FRONT_PASSWORD)
        expect(page).to_have_url(f"{URL}/candidatos")
        expect(page.locator(".links .nav-item")).to_have_count(1); expect(page.locator(".notice")).to_have_count(0)
        for path in ["/hoje", "/agenda", "/usuarios"]:
            page.goto(URL + path); expect(page).to_have_url(f"{URL}/candidatos")
        page.locator(".brand").click(); expect(page).to_have_url(f"{URL}/candidatos")
        assert page.locator("[aria-label=Situação] option").all_inner_texts() == ["Todas as situações", "Novo", "Triagem"]

        new_id = wizard("Karina <b>Teste</b>", "(00) 95555-1234", "Manutenção", send=True)
        assert status_of(new_id) == "Triagem"
        expect(step(1)).to_have_class("done"); expect(step(2)).to_have_class("current")
        expect(step(2)).to_contain_text("Agora o RH avalia")
        for n in (3, 4, 5):
            expect(step(n)).to_contain_text("Feito pelo RH"); expect(step(n).locator(".step-head")).to_be_disabled()
        expect(page.get_by_role("button", name="Editar dados")).to_have_count(0)
        expect(page.locator(".exit-group")).to_have_count(0)
        expect(page.get_by_text("Trocar arquivo")).to_have_count(0)
        expect(page.locator("iframe.viewer")).to_have_count(1); shot("recepcao-enviado")

        second = wizard("Bruno Exemplo", "(00) 94444-1234", "Estágio", send=False)
        assert status_of(second) == "Novo"
        # Filtro por cargo: mostra quem tem QUALQUER um dos marcados, e cada pessoa mostra suas áreas.
        page.goto(URL + "/candidatos"); page.get_by_role("button", name="Filtros").click()
        group = page.get_by_role("group", name="Cargos (mostra quem tem qualquer um dos marcados)")
        group.locator("label", has_text="Manutenção").click()
        expect(page.locator(".people .who strong", has_text="Karina")).to_have_count(1)
        expect(page.locator(".people .who strong", has_text="Bruno")).to_have_count(0)
        expect(page.locator(".people .who small", has_text="Manutenção, SST").first).to_be_visible()
        group.locator("label", has_text="Estágio").click()
        expect(page.locator(".people .who strong", has_text="Bruno")).to_have_count(1)
        page.get_by_role("button", name="Limpar busca e filtros").click()
        page.goto(URL + f"/candidatos/{second}")
        expect(step(1)).to_have_class("current"); expect(step(2)).to_have_class("locked")
        expect(page.get_by_role("button", name="Enviar para triagem")).to_be_enabled(); shot("recepcao-cadastro")

        # A API também exige cargo marcado e só aceita nomes da lista.
        base = {"nome": "Sem Cargo", "telefone": "(00) 90000-1234", "escolaridade": "Médio completo", "origem": "Presencial", "recebido": date.today().isoformat(), "versao": 0}
        assert api.post(f"{URL}/api/candidates", headers=CSRF, data={**base, "cargos": []}).status == 400
        assert api.post(f"{URL}/api/candidates", headers=CSRF, data={**base, "cargos": ["Inventado"]}).status == 400

        # Sem arquivo, o envio fica bloqueado na tela e na API; anexar libera.
        third = api.post(f"{URL}/api/candidates", headers=CSRF, data={"nome": "Carla Exemplo", "telefone": "(00) 93333-1234", "cargos": ["Qualidade"],
                         "escolaridade": "Médio completo", "origem": "Presencial", "recebido": date.today().isoformat(), "versao": 0}).json()["id"]
        assert move(third, "Triagem").status == 400
        page.goto(f"{URL}/candidatos/{third}")
        send_button = page.get_by_role("button", name="Enviar para triagem")
        expect(send_button).to_be_disabled(); shot("recepcao-sem-arquivo")
        page.set_input_files(".step-body input[type=file]", file)
        expect(send_button).to_be_enabled()

        # O que a recepção não pode fazer, mesmo chamando a API direto.
        sample = api.get(f"{URL}/api/candidates").json()[0]
        for response in [
            api.put(f"{URL}/api/candidates/{second}", data={**sample, "nome": "Alterado"}, headers=CSRF),
            api.post(f"{URL}/api/candidates/{new_id}/interviews", data={"data": "2030-01-01T10:00", "tipo": "RH", "resultado": "Aguardando", "versao": 1}, headers=CSRF),
            api.put(f"{URL}/api/candidates/{new_id}/interviews/1", data={"data": "2030-01-01T10:00", "tipo": "RH", "resultado": "Aprovado", "versao": 1}, headers=CSRF),
            api.delete(f"{URL}/api/candidates/{second}", headers=CSRF),
            api.get(f"{URL}/api/users"),
            move(second, "Desistiu"), move(second, "Aprovado"), move(new_id, "Possíveis candidatos"),
            api.post(f"{URL}/api/candidates/{second}/file", headers=CSRF, multipart={"arquivo": {"name": "a.pdf", "mimeType": "application/pdf", "buffer": b"%PDF-1"}}),
        ]:
            assert response.status == 403, (response.url, response.status)
        assert move(new_id, "Triagem").status == 409
        assert len(stored_files()) == 3
        send_button.click()
        expect(page.get_by_role("alert").filter(has_text="Enviar este currículo")).to_be_visible(); shot("confirmar-envio")
        page.get_by_role("button", name="Voltar").click(); expect(step(2)).to_have_class("locked")
        send_button.click(); page.get_by_role("button", name="Confirmar envio").click(); expect(step(2)).to_have_class("current")
        sign_out(page)

        # ---------- Primeiro acesso do RH: troca obrigatória ----------
        sign_in(page, "maria.rh", temporary)
        expect(page.locator("h1")).to_have_text("Crie sua senha"); shot("trocar-senha")
        for path in ["/api/options", "/api/candidates"]:
            assert api.get(URL + path).json()["trocarSenha"] is True, path
        assert api.post(f"{URL}/api/candidates", data={}, headers=CSRF).status == 403
        page.fill("[name=current]", temporary); page.fill("[name=next]", "curta"); page.fill("[name=repeat]", "curta")
        page.get_by_role("button", name="Salvar senha").click(); expect(page.get_by_role("alert")).to_contain_text("10 caracteres")
        page.fill("[name=next]", "tem-maria.rh-dentro"); page.fill("[name=repeat]", "tem-maria.rh-dentro")
        page.get_by_role("button", name="Salvar senha").click(); expect(page.get_by_role("alert").first).to_contain_text("nome de usuário")
        page.fill("[name=next]", RH_PASSWORD); page.fill("[name=repeat]", RH_PASSWORD)
        page.get_by_role("button", name="Salvar senha").click()
        expect(page.locator(".top")).to_be_visible()
        expect(page.locator(".links a", has_text="Usuários")).to_have_count(0)
        assert api.get(f"{URL}/api/users").status == 403
        assert api.post(f"{URL}/api/users", data={"login": "intruso", "nome": "x", "perfil": "Administrador"}, headers=CSRF).status == 403

        # ---------- RH: arquivo e dados ----------
        page.goto(f"{URL}/candidatos/{new_id}")
        expect(page.locator("iframe.viewer")).to_have_count(1)
        got = api.get(f"{URL}/api/candidates/{new_id}/file")
        assert got.ok and got.body().startswith(b"%PDF") and got.headers["content-type"] == "application/pdf"
        assert got.headers["cache-control"] == "no-store"
        page.locator(".search input").fill("caldeiraria"); expect(page.locator(".people a")).to_have_count(3)
        page.locator(".search input").fill("karina sao"); expect(page.locator(".people a")).to_have_count(0)
        page.locator(".search input").fill("karina"); expect(page.locator(".people a")).to_have_count(1)
        page.locator(".search input").fill(""); shot("ficha")
        assert len(stored_files()) == 3

        # Regravar o arquivo apaga o anterior; arquivos falsos, grandes ou sem cabeçalho são recusados.
        def send(name, content, headers=CSRF):
            return api.post(f"{URL}/api/candidates/{new_id}/file", headers=headers,
                            multipart={"arquivo": {"name": name, "mimeType": "application/pdf", "buffer": content}, "texto": "novo texto"})
        assert send("x.pdf", b"<script>").status == 400
        assert send("x.html", b"%PDF-1.4").status == 400
        assert send("x.pdf", b"%PDF-1.4", headers={}).status == 403
        assert send("x.pdf", b"%PDF-1.4" + b"0" * (10 * 1024 * 1024)).status == 400
        try: assert send("x.pdf", b"%PDF-1.4" + b"0" * (13 * 1024 * 1024)).status in (400, 413)
        except Exception as e: assert re.search("EPIPE|ECONNRESET|socket hang up", str(e)), e
        assert send("../../" + "n" * 250 + ".pdf", Path(file).read_bytes()).ok
        stored = next(c for c in database()["Candidatos"] if c["Id"] == new_id)
        assert len(stored["Arquivo"]) <= 200 and "/" not in stored["Arquivo"] and len(stored_files()) == 3, stored["Arquivo"]
        assert api.post(f"{URL}/api/candidates/999/file", headers=CSRF, multipart={"arquivo": {"name": "a.pdf", "mimeType": "application/pdf", "buffer": b"%PDF-1"}}).status == 404
        assert len(stored_files()) == 3

        # Validações no servidor.
        current = next(c for c in api.get(f"{URL}/api/candidates").json() if c["id"] == new_id)
        assert current["historico"] == [], "RH não vê histórico"
        assert api.post(f"{URL}/api/candidates", data={"nome": ""}, headers=CSRF).status == 400
        assert api.put(f"{URL}/api/candidates/{new_id}", data={**current, "nome": "x" * 151}, headers=CSRF).status == 400
        assert api.post(f"{URL}/api/candidates/{new_id}/status", data={"status": "Não admitido", "autorizou": False}, headers=CSRF).status == 400
        assert api.post(f"{URL}/api/candidates/{new_id}/status", data={"status": "Inventada", "autorizou": False}, headers=CSRF).status == 400
        assert api.delete(f"{URL}/api/candidates/{new_id}", headers=CSRF).status == 403
        bad = api.post(f"{URL}/api/candidates", data="{", headers={**CSRF, "Content-Type": "application/json"})
        assert bad.status == 400 and "Exception" not in bad.text()
        assert api.get(f"{URL}/api/nao-existe").status == 404

        # Editar pela tela e impedir que uma versão antiga sobrescreva.
        page.goto(f"{URL}/candidatos/{new_id}")
        page.get_by_role("button", name="Editar dados").click()
        page.fill("[name=salario]", "A combinar")
        other = api.put(f"{URL}/api/candidates/{new_id}", data={**current, "cidade": "Alterada por outra pessoa"}, headers=CSRF)
        assert other.ok and other.json()["versao"] == current["versao"] + 1, other.text()
        page.get_by_role("button", name="Salvar alterações").click()
        expect(page.locator("dialog [role=alert]")).to_contain_text("Outra pessoa alterou"); shot("conflito")
        page.get_by_role("button", name="Cancelar").click(); page.get_by_role("button", name="Descartar").click()
        expect(page.locator("dialog")).to_have_count(0)
        page.get_by_role("button", name="Editar dados").click()
        expect(page.locator("[name=cidade]")).to_have_value("Alterada por outra pessoa")
        page.fill("[name=salario]", "A combinar"); page.get_by_role("button", name="Salvar alterações").click()
        expect(page.locator("dialog")).to_have_count(0)

        # ---------- RH: passo a passo, sem pular etapas ----------
        def interview_data(result="Aguardando", when=None):
            return {"data": when or "2030-01-01T10:00", "tipo": "RH", "quem": "Entrevistador B", "resultado": result, "obs": "", "versao": 1}

        def schedule(button="Agendar entrevista"):
            page.get_by_role("button", name=button).click()
            page.fill("[name=date]", tomorrow); page.fill("[name=hour]", "10:00"); page.fill("[name=quem]", "Entrevistador A")
            page.get_by_role("button", name="Agendar", exact=True).click(); expect(page.locator("dialog")).to_have_count(0)

        tomorrow = (date.today() + timedelta(days=1)).isoformat()
        fresh = api.post(f"{URL}/api/candidates", headers=CSRF, data={"nome": "Diego Exemplo", "telefone": "(00) 92222-1234", "cargos": ["Estágio"],
                         "escolaridade": "Médio completo", "origem": "Presencial", "recebido": date.today().isoformat(), "versao": 0}).json()["id"]
        for target in ["Entrevista agendada", "Entrevistado", "Aprovado", "Admitido", "Não admitido", "Desistiu", "Possíveis candidatos", "Novo"]:
            assert move(fresh, target, motivo="Vaga cancelada").status == 409, target
        assert api.post(f"{URL}/api/candidates/{fresh}/interviews", data=interview_data(), headers=CSRF).status == 409
        for target in ["Entrevista agendada", "Entrevistado", "Aprovado", "Admitido", "Triagem"]:
            assert move(new_id, target).status == 409, target
        assert status_of(new_id) == "Triagem" and status_of(fresh) == "Novo"

        page.goto(f"{URL}/candidatos/{new_id}")
        expect(step(2)).to_have_class("current")
        for n in (3, 4, 5):
            expect(step(n)).to_have_class("locked"); expect(step(n).locator(".step-head")).to_be_disabled()
        shot("passo-triagem")
        schedule(); expect(step(3)).to_have_class("current"); expect(step(4)).to_have_class("locked")
        expect(step(3)).to_contain_text("Registre o resultado"); shot("passo-entrevista")
        assert move(new_id, "Aprovado").status == 409
        interview = next(c for c in api.get(f"{URL}/api/candidates").json() if c["id"] == new_id)["entrevistas"][0]
        assert interview["id"] > 0 and interview["versao"] == 1
        page.goto(URL + "/hoje"); expect(page.locator("main")).to_contain_text("Karina"); shot("hoje")
        page.goto(URL + "/agenda"); expect(page.locator(".timeline li")).to_have_count(1); shot("agenda")
        page.goto(f"{URL}/candidatos/{new_id}")

        # Uma segunda entrevista pendente segura a decisão.
        schedule("Agendar outra entrevista")
        expect(page.locator(".interviews li")).to_have_count(2)
        page.locator(".interview-actions").get_by_role("button", name="Aprovado").first.click()
        expect(page.locator(".interview-actions").get_by_role("button", name="Aprovado")).to_have_count(1)
        expect(step(3)).to_have_class("current"); expect(step(4)).to_have_class("locked")
        page.locator(".interview-actions").get_by_role("button", name="Não compareceu").click()
        expect(step(4)).to_have_class("current"); expect(step(5)).to_have_class("locked"); shot("passo-decisao")
        stale = api.put(f"{URL}/api/candidates/{new_id}/interviews/{interview['id']}", data=interview, headers=CSRF)
        assert stale.status == 409, stale.text()
        assert api.put(f"{URL}/api/candidates/{new_id}/interviews/999", data=interview, headers=CSRF).status == 404
        assert move(new_id, "Admitido").status == 409

        page.get_by_role("button", name="Aprovar candidato").click()
        assert status_of(new_id) == "Entrevistado"
        page.get_by_role("button", name="Confirmar aprovação").click()
        expect(step(5)).to_have_class("current")
        done = next(c for c in api.get(f"{URL}/api/candidates").json() if c["id"] == new_id)["entrevistas"][0]
        url = f"{URL}/api/candidates/{new_id}/interviews/{done['id']}"
        assert api.put(url, data={**done, "resultado": "Reprovado"}, headers=CSRF).status == 409
        noted = api.put(url, data={**done, "obs": "Anotação depois da aprovação"}, headers=CSRF)
        assert noted.ok and noted.json()["status"] == "Aprovado", noted.text()
        page.reload()
        page.get_by_role("button", name="Registrar admissão").click(); shot("passo-admissao")
        page.get_by_role("button", name="Confirmar admissão").click()
        expect(step(5)).to_contain_text("Admitido em"); expect(page.locator(".exit-group")).to_have_count(0); shot("admitido")
        expect(page.get_by_role("button", name=re.compile("Reabrir"))).to_have_count(0)
        assert move(new_id, "Triagem").status == 409 and move(new_id, "Desistiu").status == 409

        # Encerrar, reabrir e voltar para o passo certo.
        page.goto(f"{URL}/candidatos/{third}")
        schedule()
        page.get_by_role("button", name="Desistiu").click(); page.fill("dialog [name=obs]", "Observação reservada do RH")
        page.get_by_role("button", name="Confirmar").click()
        expect(page.locator(".outcome")).to_contain_text("Desistiu")
        assert api.post(f"{URL}/api/candidates/{third}/interviews", data=interview_data(), headers=CSRF).status == 409
        page.get_by_role("button", name="Reabrir (volta para triagem)").click()
        expect(page.locator(".outcome [role=alert]")).to_contain_text("Reabrir e voltar para a triagem?")
        page.get_by_role("button", name="Voltar").click(); expect(page.locator(".outcome")).to_contain_text("Desistiu")
        page.get_by_role("button", name="Reabrir (volta para triagem)").click(); page.locator(".outcome").get_by_role("button", name="Confirmar", exact=True).click()
        expect(step(3)).to_have_class("current")  # havia entrevista sem resultado
        page.locator(".interview-actions").get_by_role("button", name="Não compareceu").click()
        expect(step(3)).to_contain_text("Nenhuma entrevista foi realizada"); expect(step(4)).to_have_class("locked")

        page.get_by_role("button", name="Não admitir").click()
        page.get_by_role("button", name="Confirmar").click()
        expect(page.locator("dialog [role=alert]")).to_contain_text("motivo")
        page.locator(".chips label", has_text="Vaga cancelada").click(); shot("nao-admitir")
        page.get_by_role("button", name="Confirmar").click()
        expect(page.locator(".outcome")).to_contain_text("Vaga cancelada"); shot("encerrado")
        page.reload(); expect(page.locator(".outcome")).to_contain_text("Vaga cancelada")
        page.get_by_role("button", name="Reabrir (volta para triagem)").click(); page.locator(".outcome").get_by_role("button", name="Confirmar", exact=True).click()
        expect(step(2)).to_have_class("current")
        expect(step(3).locator(".step-head")).to_be_enabled(); step(3).locator(".step-head").click()
        expect(page.locator(".interviews li")).to_have_count(1)

        # A recepção só enxerga Cadastro e Triagem, sem anotações do RH.
        front, front_page = window()
        r = front.request.post(f"{URL}/api/login", data={"usuario": "rita", "senha": FRONT_PASSWORD}, headers=CSRF)
        assert r.ok, r.text()
        seen = front.request.get(f"{URL}/api/candidates").json()
        assert sorted(c["id"] for c in seen) == sorted([second, third, fresh]), seen
        for c in seen:
            assert c["entrevistas"] == [] and c["historico"] == [] and c["obs"] == "" and c["motivo"] == "", c
        assert "reservada" not in front.request.get(f"{URL}/api/candidates").text()
        assert front.request.get(f"{URL}/api/candidates/{new_id}/file").status == 404
        assert front.request.get(f"{URL}/api/candidates/{third}/file").ok
        front_page.goto(f"{URL}/candidatos/{new_id}")
        expect(front_page.locator(".blank")).to_contain_text("não está disponível")
        front.close()

        # Troca voluntária de senha, pela janela.
        page.get_by_role("button", name="Trocar senha").click()
        page.fill("dialog [name=current]", "errada"); page.fill("dialog [name=next]", RH_PASSWORD + "!"); page.fill("dialog [name=repeat]", RH_PASSWORD + "!")
        page.get_by_role("button", name="Salvar senha").click(); expect(page.locator("dialog [role=alert]")).to_contain_text("não confere")
        page.fill("dialog [name=current]", RH_PASSWORD); page.get_by_role("button", name="Salvar senha").click()
        expect(page.locator("dialog")).to_have_count(0); expect(page.locator(".top")).to_be_visible()

        # Sair invalida o cookie, mesmo que alguém o tenha copiado.
        copied = context.cookies()
        sign_out(page)
        thief, _ = window(); thief.add_cookies(copied)
        assert thief.request.get(f"{URL}/api/candidates").status == 401
        thief.close()

        # ---------- Administrador: histórico, redefinição, desativação e exclusão ----------
        rh_context, rh_page = window()
        sign_in(rh_page, "joao.rh", temporary2)
        rh_page.fill("[name=current]", temporary2); rh_page.fill("[name=next]", RH2_PASSWORD); rh_page.fill("[name=repeat]", RH2_PASSWORD)
        rh_page.get_by_role("button", name="Salvar senha").click(); expect(rh_page.locator(".top")).to_be_visible()

        sign_in(page, "admin", ADMIN_PASSWORD); expect(page.locator(".top")).to_be_visible()
        page.get_by_role("button", name="Modo escuro").click(); shot("hoje-escuro")
        page.reload(); expect(page.locator("html")).to_have_attribute("data-bs-theme", "dark")
        page.goto(f"{URL}/candidatos/{new_id}")
        page.get_by_role("tab", name="Histórico").click(); expect(page.locator(".history li").first).to_contain_text("Situação: Admitido")
        expect(page.locator(".history")).to_contain_text("Maria do RH"); shot("ficha-escuro")
        # ---------- Duas pessoas ao mesmo tempo: ficha aberta e atualização automática ----------
        def pulse(p): p.evaluate("window.dispatchEvent(new Event('focus'))")  # o pulso normal é a cada 15 s
        note = lambda p: p.locator(".presence-note")
        expect(note(page)).to_have_count(0)
        rh_page.goto(f"{URL}/candidatos/{new_id}")
        expect(note(rh_page)).to_contain_text("está com esta ficha aberta")      # o administrador já estava na ficha
        pulse(page); expect(note(page)).to_contain_text("João"); shot("ficha-aberta-por-outra-pessoa")
        rh_page.goto(URL + "/hoje")                                                # sair da ficha avisa que fechou
        rh_page.wait_for_timeout(700); pulse(page); expect(note(page)).to_have_count(0)
        # O pulso só aceita o formato "tipo:número" e exige login e cabeçalho.
        assert api.post(f"{URL}/api/pulse", data={"ficha": "<script>"}, headers=CSRF).json()["outros"] == []
        assert api.post(f"{URL}/api/pulse", data={"ficha": "c:1"}).status == 403
        assert p.request.new_context().post(f"{URL}/api/pulse", data={"ficha": "c:1"}, headers=CSRF).status == 401
        reopen = {"status": "Triagem", "motivo": "x" * 10, "obs": "", "autorizou": False, "autorizouEm": ""}
        assert rh_context.request.post(f"{URL}/api/candidates/{new_id}/status", data=reopen, headers=CSRF).status == 409  # RH não reabre admissão
        # Uma alteração feita por outra pessoa aparece sem recarregar a página.
        made = rh_context.request.post(f"{URL}/api/candidates", headers=CSRF, data={"nome": "Atualização Automática", "telefone": "(00) 94444-1234", "cargos": ["Qualidade"],
                                       "escolaridade": "Médio completo", "origem": "Presencial", "recebido": date.today().isoformat(), "versao": 0})
        assert made.ok, made.text()
        expect(page.locator(".people a", has_text="Atualização Automática")).to_have_count(0)
        pulse(page); expect(page.locator(".people a", has_text="Atualização Automática")).to_be_visible()
        assert api.delete(f"{URL}/api/candidates/{made.json()['id']}", headers=CSRF).status == 204
        pulse(page); expect(page.locator(".people a", has_text="Atualização Automática")).to_have_count(0)

        page.goto(URL + "/usuarios"); expect(page.locator(".accounts li")).to_have_count(4); shot("usuarios-escuro")
        joao = page.locator(".accounts li", has_text="joao.rh")
        joao.get_by_role("button", name="Editar").click()
        page.get_by_label("Pode entrar no sistema").uncheck(); page.get_by_role("button", name="Salvar usuário").click()
        expect(joao).to_contain_text("Desativado")
        assert rh_context.request.get(f"{URL}/api/candidates").status == 401, "desativado continua dentro"
        r = rh_context.request.post(f"{URL}/api/login", data={"usuario": "joao.rh", "senha": RH2_PASSWORD}, headers=CSRF)
        assert r.status == 400
        rh_page.reload(); expect(rh_page.locator("app-login")).to_be_visible()
        joao.get_by_role("button", name="Editar").click()
        page.get_by_label("Pode entrar no sistema").check(); page.get_by_role("button", name="Salvar usuário").click()
        expect(joao).not_to_contain_text("Desativado")

        # Cinco erros bloqueiam, mesmo com a senha certa depois; nova senha desbloqueia.
        for _ in range(5): api.post(f"{URL}/api/login", data={"usuario": "maria.rh", "senha": "x"}, headers=CSRF)
        # (o login acima falha e mantém a sessão do administrador)
        locked = rh_context.request.post(f"{URL}/api/login", data={"usuario": "maria.rh", "senha": RH_PASSWORD + "!"}, headers=CSRF)
        assert locked.status == 400 and "bloqueado" in locked.json()["erro"]
        page.reload(); maria = page.locator(".accounts li", has_text="maria.rh")
        expect(maria).to_contain_text("Bloqueado")
        maria.get_by_role("button", name="Nova senha").click(); page.get_by_role("button", name="Gerar nova senha").click()
        reset = page.locator(".secret code").inner_text(); page.get_by_role("button", name="Já anotei").click()
        expect(maria).to_contain_text("Senha temporária")
        assert rh_context.request.post(f"{URL}/api/login", data={"usuario": "maria.rh", "senha": reset}, headers=CSRF).json()["trocarSenha"]

        # Banco fora do ar: mensagem clara, sem detalhes internos.
        Path(str(DB) + ".fora").touch()
        down = api.get(f"{URL}/api/candidates")
        assert down.status == 503 and "banco de dados" in down.json()["erro"] and "Simulado" not in down.text(), down.text()
        Path(str(DB) + ".fora").unlink()

        page.goto(f"{URL}/candidatos/{new_id}")
        # Reabrir uma admissão: só o administrador, com confirmação e motivo no histórico.
        reopen["motivo"] = ""
        assert api.post(f"{URL}/api/candidates/{new_id}/status", data=reopen, headers=CSRF).status == 400  # sem motivo
        page.get_by_role("button", name=re.compile("Reabrir cadastro")).click()
        why, confirm = page.get_by_label("Motivo da reabertura"), page.get_by_role("button", name="Confirmar reabertura")
        expect(confirm).to_be_disabled(); why.fill("abc"); expect(confirm).to_be_disabled(); shot("reabrir-admissao")
        page.get_by_role("button", name="Voltar").click(); expect(page.get_by_role("button", name=re.compile("Reabrir cadastro"))).to_be_visible()
        page.get_by_role("button", name=re.compile("Reabrir cadastro")).click()
        page.get_by_label("Motivo da reabertura").fill("Admissão registrada na pessoa errada"); confirm.click()
        expect(step(2)).to_have_class("current")
        page.get_by_role("tab", name="Histórico").click()
        expect(page.locator(".history li").first).to_contain_text("Motivo: Admissão registrada na pessoa errada")
        page.get_by_role("tab", name="Perfil").click()
        page.get_by_role("button", name="Excluir candidato").click(); page.get_by_role("button", name="Excluir definitivamente").click()
        expect(page.locator(".people a")).to_have_count(3)
        assert api.get(f"{URL}/api/candidates/{new_id}/file").status == 404 and len(stored_files()) == 2

        # ---------- Telas estreitas ----------
        sample = {"nome": "Ana Exemplo com um Nome Bastante Comprido da Silva", "telefone": "(00) 91111-2222", "cargos": ["Auxiliar de Produção"],
                  "escolaridade": "Médio completo", "origem": "Presencial", "recebido": date.today().isoformat(), "versao": 0}
        sample_id = api.post(f"{URL}/api/candidates", data=sample, headers=CSRF).json()["id"]
        page.set_viewport_size({"width": 390, "height": 820})
        for path, name in [("/hoje", "celular-hoje"), ("/candidatos", "celular-lista"), (f"/candidatos/{sample_id}", "celular-ficha"), ("/usuarios", "celular-usuarios")]:
            page.goto(URL + path); page.wait_for_load_state("networkidle")
            expect(page.locator("h1, .person h2").first).to_be_attached(); page.wait_for_timeout(300); shot(name)
            assert page.evaluate("document.documentElement.scrollWidth <= innerWidth"), path
        page.goto(URL + "/candidatos"); page.wait_for_load_state("networkidle"); page.locator(".top .new").click()
        page.set_input_files("dialog input[type=file]", file); expect(page.locator(".drop small")).to_contain_text("Texto lido")
        for width in (390, 320):
            page.set_viewport_size({"width": width, "height": 820}); page.wait_for_timeout(300); shot(f"passo-celular-{width}")
            assert page.evaluate("[...document.querySelectorAll('dialog, dialog .body, .wizard')].every(e => e.scrollWidth <= e.clientWidth + 1)"), width
        page.set_viewport_size({"width": 390, "height": 820})
        page.goto(URL + "/hoje")
        page.get_by_role("button", name="Abrir menu").click(); expect(page.locator(".links")).to_be_visible(); shot("celular-menu")
        assert page.evaluate("document.documentElement.scrollWidth <= innerWidth"), "menu"
        for width in (320, 1000, 1366):
            page.set_viewport_size({"width": width, "height": 700})
            for path in ["/hoje", "/usuarios", f"/candidatos/{sample_id}"]:
                page.goto(URL + path); page.wait_for_load_state("networkidle")
                expect(page.locator("h1, .person h2").first).to_be_attached(); page.wait_for_timeout(300)  # tela já desenhada
                assert page.evaluate("document.documentElement.scrollWidth <= innerWidth"), f"{width}{path}"
            shot(f"largura-{width}")

        # ---------- Limite de pedidos ----------
        # A janela é fixa de 1 minuto: o dobro de tentativas garante o bloqueio mesmo se ela virar no meio.
        assert any(api.post(f"{URL}/api/login", data={"usuario": "ninguem", "senha": "x"}, headers=CSRF).status == 429 for _ in range(130)), "login sem limite"
        assert any(api.get(f"{URL}/api/me").status == 429 for _ in range(620)), "API sem limite"
        assert "Muitas solicitações" in api.get(f"{URL}/api/me").json()["erro"]

        assert not errors, errors
        browser.close()

        # ---------- Configuração de produção: cookie só em HTTPS ----------
        production = api_process(5140, "Production")
        request = urllib.request.Request("http://127.0.0.1:5140/api/login", method="POST",
            data=json.dumps({"usuario": "admin", "senha": ADMIN_PASSWORD}).encode(), headers={**CSRF, "Content-Type": "application/json"})
        set_cookie = urllib.request.urlopen(request).headers["set-cookie"].lower()
        assert all(flag in set_cookie for flag in ("secure", "httponly", "samesite=strict")), set_cookie

        audit = "\n".join(database()["Auditoria"])
        for action in ["login", "login-recusado", "usuario-criado", "senha-trocada", "usuario-alterado", "senha-redefinida", "candidato-excluido"]:
            assert f"|{action}|" in audit, action
        for secret in [ADMIN_PASSWORD, RH_PASSWORD, FRONT_PASSWORD, temporary, reset]:
            assert secret not in DB.read_text() and all(secret not in f.read_text() for f in TMP.glob("*.log"))
    print("OK. Telas em", SHOTS)
finally:
    for process in (server, production):
        if process: process.kill()
    if "SHOTS" not in os.environ: print("Arquivos do teste em", TMP)
