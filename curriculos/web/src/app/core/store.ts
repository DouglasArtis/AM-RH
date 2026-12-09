// Estado do aplicativo do RH: tipos dos dados trocados com a API, funções de formatação e a Store.
// "interface" e "type" descrevem o formato dos dados; existem só na compilação e não geram código.
// Os nomes dos campos (em português) são os mesmos do JSON da API.
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Observable, firstValueFrom } from 'rxjs';

/** Perfis de acesso: Administrador faz tudo, RH conduz o processo e Recepcionista só cadastra e envia para a triagem. */
export type Role = 'Administrador' | 'RH' | 'Recepcionista';
export interface User { login: string; nome: string; perfil: Role; trocarSenha: boolean }
export interface Account { id: number; login: string; nome: string; perfil: Role; ativo: boolean; trocarSenha: boolean; bloqueado: boolean }
export interface Interview { id: number; data: string; tipo: string; quem: string; resultado: string; obs: string; versao: number }
/** Dados que a tela de cadastro edita. O candidato completo (Candidate) acrescenta situação, entrevistas e histórico. */
export interface Profile {
  nome: string; telefone: string; email: string; cidade: string; cargos: string[]; escolaridade: string;
  resumo: string; palavras: string; recebido: string; origem: string; salario: string; disponibilidade: string;
  /** Versão lida do servidor: evita que uma edição apague outra. */
  versao: number;
}
/** "extends" acrescenta campos aos de Profile. revisarEm é calculado pela API (prazo de guarda do cadastro encerrado). */
export interface Candidate extends Profile {
  id: number; cargoAntigo: string; arquivo: string; arquivoId: string; texto: string; status: string; desde: string; motivo: string;
  obs: string; autorizou: boolean; autorizouEm: string; revisarEm: string; entrevistas: Interview[];
  historico: { quando: string; quem: string; texto: string }[];
}
export interface Options {
  situacoes: string[]; motivos: string[]; escolaridades: string[]; origens: string[]; tipos: string[]; resultados: string[]; cargos: string[];
}
/** Cargos marcados; enquanto não há nenhum, mostra o texto digitado antes das caixinhas. */
export const cargoText = (c: Pick<Candidate, 'cargos' | 'cargoAntigo'>) =>
  c.cargos.length ? c.cargos.join(', ') : c.cargoAntigo ? `${c.cargoAntigo} (digitado antes)` : 'Sem cargo marcado';
/** Filtros da lista de candidatos. "cargos" vazio não filtra; com itens, mostra quem tem qualquer um deles. */
export interface Filters { q: string; status: string; cargos: string[]; escolaridade: string; cidade: string }
/** Pick escolhe, entre os campos de Candidate, só os que uma mudança de situação envia. */
export type StatusChange = Pick<Candidate, 'status' | 'motivo' | 'obs' | 'autorizou' | 'autorizouEm'>;

/** Caminho normal de um candidato. As demais situações são saídas desse caminho. */
export const TRAIL = ['Novo', 'Triagem', 'Entrevista agendada', 'Entrevistado', 'Aprovado', 'Admitido'];
export const EXITS = ['Não admitido', 'Desistiu', 'Possíveis candidatos'];

// ---------- Datas ----------
// As datas trafegam como texto ISO ("2026-12-09" e "2026-12-09T14:30"). "local" acrescenta "T00:00" a um dia sem hora:
// sem isso o navegador leria o texto como UTC e mostraria o dia anterior no Brasil.
const pad = (n: number) => String(n).padStart(2, '0');
export const isoDay = (d = new Date()) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
export const isoNow = () => { const d = new Date(); return `${isoDay(d)}T${pad(d.getHours())}:${pad(d.getMinutes())}`; };
const local = (iso: string) => new Date(iso.length === 10 ? `${iso}T00:00` : iso);
export const brDate = (iso: string) => (iso ? local(iso).toLocaleDateString('pt-BR') : '');
export const longDate = (iso: string) => local(iso).toLocaleDateString('pt-BR', { weekday: 'long', day: 'numeric', month: 'long' });
export const time = (iso: string) => iso.slice(11, 16);
export function dayLabel(iso: string) {
  const diff = Math.round((local(iso.slice(0, 10)).getTime() - local(isoDay()).getTime()) / 86_400_000);
  return diff === 0 ? 'Hoje' : diff === 1 ? 'Amanhã' : diff === -1 ? 'Ontem' : longDate(iso.slice(0, 10));
}
export const initials = (name: string) => {
  const parts = name.trim().split(/\s+/);
  return ((parts[0]?.[0] ?? '') + (parts.length > 1 ? parts[parts.length - 1][0] : '')).toUpperCase();
};
/** Texto sem acento e em minúsculas, para a busca achar "acao" em "Ação". \p{M} são as marcas de acento separadas por normalize('NFD'). */
export const norm = (s: string) => s.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();
export const digits = (s: string) => s.replace(/\D/g, '');

/** Qual janela está aberta. Cada opção da união (|) carrega o que a janela precisa para abrir. */
export type Modal =
  | { kind: 'profile'; id?: number }
  | { kind: 'password' }
  | { kind: 'status'; id: number; status: string }
  | { kind: 'interview'; id: number; interviewId?: number };

/**
 * O "estado" do aplicativo: usuário logado, listas vindas da API e as operações que mudam esses dados.
 * Todas as telas leem daqui, então uma alteração aparece em todas ao mesmo tempo.
 *
 * Recursos do Angular usados:
 * - @Injectable({ providedIn: 'root' }): existe uma única instância para a aplicação inteira.
 * - inject(X): pede ao Angular a instância de X, no lugar de receber X no construtor.
 * - signal(valor): caixa reativa. Lê-se com minhaCaixa(), troca-se com .set(novo) ou .update(fn), e toda tela que leu a caixa é redesenhada.
 * - computed(() => ...): valor calculado a partir de signals; recalcula sozinho e só quando algo que ele leu muda.
 * - async/await espera a resposta da API sem travar a tela; firstValueFrom converte a resposta do HttpClient em Promise.
 */
@Injectable({ providedIn: 'root' })
export class Store {
  private http = inject(HttpClient);
  private router = inject(Router);

  /** undefined = ainda verificando; null = sem login. */
  readonly user = signal<User | null | undefined>(undefined);
  readonly options = signal<Options>({ situacoes: [], motivos: [], escolaridades: [], origens: [], tipos: [], resultados: [], cargos: [] });
  readonly candidates = signal<Candidate[]>([]);
  readonly loadError = signal('');
  readonly modal = signal<Modal | null>(null);
  readonly toast = signal<{ text: string; error?: boolean } | null>(null);
  readonly filters = signal<Filters>({ q: '', status: '', cargos: [], escolaridade: '', cidade: '' });
  /** Serve para a tela esconder o que não é do perfil. Quem de fato barra é a API. */
  readonly isAdmin = computed(() => this.user()?.perfil === 'Administrador');
  /** Recepção: cadastra e envia para triagem. Serve para a tela; quem protege é a API. */
  readonly isReception = computed(() => {
    const user = this.user();
    return !!user && user.perfil !== 'Administrador' && user.perfil !== 'RH';
  });

  /** Todas as entrevistas de todos os candidatos, da mais antiga para a mais nova. flatMap junta as listas de cada candidato em uma só. */
  readonly interviews = computed(() =>
    this.candidates()
      .flatMap((candidate) => candidate.entrevistas.map((interview) => ({ candidate, interview })))
      .sort((a, b) => a.interview.data.localeCompare(b.interview.data)),
  );

  /** O que está esperando uma ação do RH, do mais urgente para o menos. */
  readonly pending = computed(() => {
    const list = this.candidates();
    const late = this.interviews()
      .filter((x) => x.interview.resultado === 'Aguardando' && x.interview.data < isoNow())
      .map((x) => ({ candidate: x.candidate, why: `Entrevista de ${brDate(x.interview.data)} sem resultado`, action: 'Registrar resultado', interviewId: x.interview.id as number | undefined }));
    const rest = (filter: (c: Candidate) => boolean, why: (c: Candidate) => string, action: string) =>
      list.filter(filter).map((candidate) => ({ candidate, why: why(candidate), action, interviewId: undefined as number | undefined }));
    return [
      ...late,
      ...rest((c) => c.status === 'Aprovado', (c) => `Aprovado desde ${brDate(c.desde)}`, 'Ver admissão'),
      ...rest((c) => c.status === 'Entrevistado', () => 'Entrevistas concluídas, falta decidir', 'Decidir'),
      ...rest((c) => c.status === 'Triagem', (c) => `Em triagem desde ${brDate(c.desde)}`, 'Avaliar'),
      ...rest((c) => c.status === 'Novo', (c) => `Recebido em ${brDate(c.recebido)}, falta enviar para triagem`, 'Abrir'),
      ...rest((c) => !!c.revisarEm && c.revisarEm <= isoDay(), (c) => `Prazo de guarda venceu em ${brDate(c.revisarEm)}`, 'Revisar'),
    ];
  });

  /** Toda chamada à API passa por aqui: traduz os erros HTTP em mensagens para a tela (401 = sessão acabou, 403 = sem permissão, 409 = outra pessoa alterou). */
  private async call<T>(request: Observable<T>): Promise<T> {
    try {
      return await firstValueFrom(request);
    } catch (e) {
      const error = e as HttpErrorResponse;
      if (error.status === 401) { this.clear(); throw new Error('Sua sessão terminou. Entre novamente.'); }
      if (error.status === 403 && error.error?.trocarSenha) this.user.update((u) => u && { ...u, trocarSenha: true });
      // Outra pessoa alterou o cadastro: atualiza a lista para a próxima edição partir do dado novo.
      if (error.status === 409) this.reload();
      if (error.status === 403) throw new Error(error.error?.erro ?? 'Seu perfil não permite essa ação.');
      throw new Error(error.error?.erro ?? 'Não foi possível concluir. Verifique a conexão e tente novamente.');
    }
  }

  /** Ao abrir o aplicativo: pergunta à API se ainda há sessão válida. */
  async start() {
    try { await this.enter(await this.call(this.http.get<User>('/api/me'))); }
    catch { this.user.set(null); }
  }
  async login(usuario: string, senha: string) {
    let user: User;
    try { user = await firstValueFrom(this.http.post<User>('/api/login', { usuario, senha })); }
    catch (e) { throw new Error((e as HttpErrorResponse).error?.erro ?? 'O servidor não respondeu. Tente novamente.'); }
    await this.enter(user);
  }
  /** Depois do login: carrega os dados e liga o pulso. Com senha temporária, espera a troca antes de carregar. */
  private async enter(user: User) {
    this.user.set(user);
    if (!user.trocarSenha) { await this.reload(); this.startPulse(); }
  }
  async changePassword(atual: string, nova: string) {
    await this.enter(await this.call(this.http.post<User>('/api/password', { atual, nova })));
  }

  /** Ao voltar para a janela, confere na hora se algo mudou. */
  refresh() { this.pulse(); }
  /** Busca de novo as listas e os candidatos. Com quiet, uma falha não aparece na tela (usado pelo pulso). Devolve se deu certo. */
  async reload(quiet = false): Promise<boolean> {
    this.loadError.set('');
    try {
      this.options.set(await this.call(this.http.get<Options>('/api/options')));
      this.candidates.set(await this.call(this.http.get<Candidate[]>('/api/candidates')));
    } catch (e) { if (!quiet) this.loadError.set((e as Error).message); return false; }
    return true;
  }
  // ---------- Pulso: quem está com a ficha aberta e o que mudou ----------
  /** Nomes das outras pessoas que estão com a mesma ficha aberta agora. */
  readonly others = signal<string[]>([]);
  private watching = '';
  private rev = '';
  private pulseTimer?: ReturnType<typeof setInterval>;
  private watchTimer?: ReturnType<typeof setTimeout>;
  /** Informa qual ficha está aberta ('' = nenhuma). Pequena espera para não avisar a cada clique numa lista. */
  watch(ficha: string) {
    if (ficha === this.watching) return;
    this.watching = ficha;
    this.others.set([]);
    clearTimeout(this.watchTimer);
    this.watchTimer = setTimeout(() => this.pulse(), 400);
  }
  /** Ao fechar ou recarregar a aba, avisa na hora que a ficha fechou (sem isso o aviso some só depois de 90 s). */
  leave() {
    if (!this.user() || !this.watching) return;
    fetch('/api/pulse', { method: 'POST', keepalive: true, headers: { 'Content-Type': 'application/json', 'X-AMRH': '1' }, body: JSON.stringify({ ficha: '' }) }).catch(() => {});
  }
  private startPulse() {
    clearInterval(this.pulseTimer);
    this.pulseTimer = setInterval(() => this.pulse(), 15_000);
  }
  /** A cada 15 s (e ao voltar para a janela): avisa a ficha aberta e recarrega as listas só se algo mudou. */
  private async pulse() {
    const user = this.user();
    if (!user || user.trocarSenha || document.hidden) return;
    try {
      const r = await this.call(this.http.post<{ rev: string; outros: string[] }>('/api/pulse', { ficha: this.watching }));
      this.others.set(r.outros);
      // Com uma janela de edição aberta, a recarga espera: a próxima batida tenta de novo.
      if (r.rev !== this.rev && !this.modal() && (await this.reload(true))) this.rev = r.rev;
    } catch { /* sem rede por um instante: a próxima batida tenta de novo */ }
  }
  async logout() {
    await this.call(this.http.post('/api/logout', {}));
    this.clear();
    this.router.navigate(['/hoje']);
  }
  /** Nada de uma sessão fica na tela para a próxima. */
  private clear() {
    clearInterval(this.pulseTimer);
    this.others.set([]);
    this.rev = '';
    this.candidates.set([]);
    this.filters.set({ q: '', status: '', cargos: [], escolaridade: '', cidade: '' });
    this.modal.set(null);
    this.toast.set(null);
    this.user.set(null);
  }

  // ---------- Usuários (administrador) ----------
  listUsers() { return this.call(this.http.get<Account[]>('/api/users')); }
  createUser(u: { login: string; nome: string; perfil: Role }) {
    return this.call(this.http.post<{ usuario: Account; senhaTemporaria: string }>('/api/users', u));
  }
  updateUser(id: number, u: { nome: string; perfil: Role; ativo: boolean }) { return this.call(this.http.put<Account>(`/api/users/${id}`, u)); }
  resetPassword(id: number) {
    return this.call(this.http.post<{ usuario: Account; senhaTemporaria: string }>(`/api/users/${id}/password`, {}));
  }

  /** Abre a lista de candidatos já filtrada por uma situação ('' = todas). */
  show(status: string) {
    this.filters.set({ q: '', status, cargos: [], escolaridade: '', cidade: '' });
    this.router.navigate(['/candidatos']);
  }

  find(id: number) { return this.candidates().find((c) => c.id === id); }
  /** Coloca o candidato devolvido pela API na lista (troca o antigo ou inclui no começo), sem precisar recarregar tudo. */
  private put(c: Candidate) {
    this.candidates.update((list) => (list.some((x) => x.id === c.id) ? list.map((x) => (x.id === c.id ? c : x)) : [c, ...list]));
    return c;
  }

  /** Cadastra (sem id) ou edita (com id) os dados do candidato. */
  async saveProfile(id: number | undefined, p: Profile) {
    return this.put(await this.call(id ? this.http.put<Candidate>(`/api/candidates/${id}`, p) : this.http.post<Candidate>('/api/candidates', p)));
  }
  /** Envia o currículo e o texto extraído dele (para a busca) em um formulário multipart. */
  async upload(id: number, file: File, text: string) {
    const body = new FormData();
    body.append('arquivo', file);
    body.append('texto', text);
    return this.put(await this.call(this.http.post<Candidate>(`/api/candidates/${id}/file`, body)));
  }
  async setStatus(id: number, change: StatusChange) {
    return this.put(await this.call(this.http.post<Candidate>(`/api/candidates/${id}/status`, change)));
  }
  /** Cria a entrevista (sem id) ou atualiza o resultado dela (com id). */
  async saveInterview(id: number, interview: Interview) {
    const url = `/api/candidates/${id}/interviews`;
    return this.put(await this.call(interview.id ? this.http.put<Candidate>(`${url}/${interview.id}`, interview) : this.http.post<Candidate>(url, interview)));
  }
  async remove(id: number) {
    await this.call(this.http.delete(`/api/candidates/${id}`));
    this.candidates.update((list) => list.filter((c) => c.id !== id));
  }

  private toastTimer?: ReturnType<typeof setTimeout>;
  /** Mostra uma mensagem rápida na tela; erro fica mais tempo (8 s) que sucesso (3,5 s). */
  notify(text: string, error = false) {
    clearTimeout(this.toastTimer);
    this.toast.set({ text, error });
    this.toastTimer = setTimeout(() => this.toast.set(null), error ? 8000 : 3500);
  }
  fail(e: unknown) { this.notify((e as Error).message, true); }

  /** Muda a situação e avisa o resultado; um erro da API vira mensagem na tela. */
  async move(c: Candidate, change: StatusChange) {
    try {
      await this.setStatus(c.id, change);
      this.notify(`${c.nome}: ${change.status}`);
    } catch (e) { this.fail(e); }
  }
}

/** Lê o texto de um PDF no próprio navegador, para a busca. Fotos e Word ficam sem texto. */
export async function readPdfText(file: File): Promise<string> {
  if (!file.name.toLowerCase().endsWith('.pdf')) return '';
  const pdfjs = await import('pdfjs-dist/legacy/build/pdf.mjs');
  pdfjs.GlobalWorkerOptions.workerSrc = 'pdf.worker.min.mjs';
  const task = pdfjs.getDocument({ data: await file.arrayBuffer() });
  try {
    const doc = await task.promise;
    let text = '';
    for (let n = 1; n <= Math.min(doc.numPages, 10); n++) {
      const content = await (await doc.getPage(n)).getTextContent();
      text += content.items.map((i) => ('str' in i ? i.str + (i.hasEOL ? '\n' : '') : '')).join('') + '\n';
    }
    return text.trim();
  } finally {
    await task.destroy();
  }
}

export const ACCEPT = '.pdf,.doc,.docx,.jpg,.jpeg,.png';
export function fileProblem(file: File) {
  if (!/\.(pdf|docx?|jpe?g|png)$/i.test(file.name)) return 'Use um arquivo PDF, Word, JPG ou PNG.';
  return file.size > 10 * 1024 * 1024 ? 'O arquivo passa de 10 MB.' : '';
}
