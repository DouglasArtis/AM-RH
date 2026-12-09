import { Component, DestroyRef, computed, effect, inject, input, linkedSignal, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Presence } from '../presence/presence';
import { DomSanitizer } from '@angular/platform-browser';
import { cargoText, ACCEPT, Candidate, EXITS, Interview, Store, brDate, dayLabel, fileProblem, initials, isoDay, readPdfText, time } from '../../core/store';

type Tab = 'curriculo' | 'perfil' | 'historico';
type StepState = 'done' | 'current' | 'locked';

/** Cada passo corresponde a uma situação; "Entrevista" cobre da marcação até o resultado. */
const STEPS = [
  { title: 'Cadastro', locked: '' },
  { title: 'Triagem', locked: 'Libera depois que o currículo for enviado.' },
  { title: 'Entrevista', locked: 'Libera quando a entrevista for agendada na triagem.' },
  { title: 'Decisão', locked: 'Libera com uma entrevista realizada e nenhuma sem resultado.' },
  { title: 'Admissão', locked: 'Libera depois da aprovação.' },
];
/** Passo atual de cada situação do caminho normal (5 = tudo concluído). */
const CURRENT: Record<string, number> = { Novo: 0, Triagem: 1, 'Entrevista agendada': 2, Entrevistado: 3, Aprovado: 4, Admitido: 5 };

/**
 * Ficha do candidato: o passo a passo (Cadastro, Triagem, Entrevista, Decisão, Admissão), o currículo, o perfil e o histórico.
 * Cada passo só abre quando o anterior foi concluído, e as ações (enviar para triagem, aprovar, admitir, reabrir) pedem confirmação.
 * A tela só reflete as regras; quem as garante é a API (Fluxo.cs).
 *
 * Recursos do Angular usados: input.required() recebe o candidato de quem abriu a ficha; computed() recalcula sozinho;
 * linkedSignal() é um signal que volta ao valor calculado quando o que ele observa muda; effect() roda quando um signal muda.
 * No HTML, @if mostra um bloco só quando a condição vale e @for repete um bloco para cada item.
 */
@Component({
  selector: 'app-dossier',
  imports: [Presence],
  templateUrl: './dossier.html',
})
export class Dossier {
  readonly cargoText = cargoText;
  store = inject(Store);
  private router = inject(Router);
  private sanitizer = inject(DomSanitizer);

  constructor() {
    // Avisa as outras pessoas que esta ficha está aberta; ao sair, avisa que fechou.
    effect(() => this.store.watch(`c:${this.candidate().id}`));
    inject(DestroyRef).onDestroy(() => this.store.watch(''));
  }
  readonly candidate = input.required<Candidate>();
  readonly exits = EXITS;
  readonly exitLabel: Record<string, string> = { 'Não admitido': 'Não admitir', Desistiu: 'Desistiu', 'Possíveis candidatos': 'Possível candidato' };
  readonly accept = ACCEPT;
  readonly brDate = brDate;
  readonly dayLabel = dayLabel;
  readonly time = time;
  readonly initials = initials;

  readonly tab = signal<Tab>('curriculo');
  readonly busy = signal(false);
  /** Motivo pedido ao reabrir uma admissão. */
  readonly reason = signal('');
  readonly full = computed(() => !this.store.isReception());
  /** -1 quando o processo foi encerrado. */
  readonly current = computed(() => CURRENT[this.candidate().status] ?? -1);
  /** Passo aberto na tela: volta para o atual sempre que o cadastro muda de passo. */
  readonly open = linkedSignal(() => Math.min(this.current(), 4));
  /** Pedido de confirmação em aberto; é descartado quando o passo muda. */
  readonly confirming = linkedSignal<number, '' | 'aprovar' | 'admitir' | 'excluir' | 'reabrir' | 'enviar' | 'reabrir-admissao'>({ source: this.current, computation: () => '' });
  /**
   * Os cinco passos mostrados na ficha, cada um com estado (feito, atual ou travado), a nota que aparece embaixo e se pode ser aberto.
   * Em cadastro encerrado, só o que de fato aconteceu aparece como feito. A recepção enxerga os passos do RH desativados.
   */
  readonly steps = computed(() => {
    const c = this.candidate();
    const current = this.current();
    const held = c.entrevistas.filter((i) => i.resultado === 'Aprovado' || i.resultado === 'Reprovado').length;
    // Em um cadastro encerrado, mostra como feito só o que de fato aconteceu.
    const reached = [true, c.entrevistas.length > 0, held > 0, false, false];
    return STEPS.map(({ title, locked }, n) => {
      const state: StepState = current < 0 ? (reached[n] ? 'done' : 'locked') : n < current ? 'done' : n === current ? 'current' : 'locked';
      const done = [
        `Recebido em ${brDate(c.recebido)}`, 'Concluída',
        c.entrevistas.length === 1 ? '1 entrevista' : `${c.entrevistas.length} entrevistas`,
        'Aprovado', `Admitido em ${brDate(c.desde)}`,
      ][n];
      // A recepção atua no cadastro; os passos do RH aparecem desativados.
      const restricted = !this.full() && n > 1;
      // Um cadastro reaberto continua mostrando as entrevistas que já teve.
      const earlier = state === 'locked' && n === 2 && c.entrevistas.length > 0;
      const note = restricted ? 'Feito pelo RH' : state === 'done' ? done : state === 'current' ? 'Passo atual'
        : earlier ? 'Há entrevistas anteriores registradas' : current < 0 ? 'Não realizada' : locked;
      const openable = (state !== 'locked' || earlier) && (this.full() || n === 0 || state === 'current');
      return { title, state, note, openable };
    });
  });
  /** Encerrar (não admitir, desistência, possível candidato) só faz sentido entre a triagem e a aprovação. */
  readonly canClose = computed(() => this.full() && this.current() >= 1 && this.current() <= 4);
  /** Depois de aprovado, os botões de resultado da entrevista somem: a API também recusa a mudança. */
  readonly resultLocked = computed(() => this.candidate().status === 'Aprovado' || this.candidate().status === 'Admitido');
  readonly waiting = computed(() => this.candidate().entrevistas.some((i) => i.resultado === 'Aguardando'));
  readonly tally = computed(() => {
    const count = (r: string) => this.candidate().entrevistas.filter((i) => i.resultado === r).length;
    return `Resultados das entrevistas: aprovado em ${count('Aprovado')}, reprovado em ${count('Reprovado')}.`;
  });
  readonly exited = computed(() => EXITS.includes(this.candidate().status));
  /** Prazo de guarda vencido: o cadastro encerrado precisa ser revisado ou excluído. */
  readonly expired = computed(() => !!this.candidate().revisarEm && this.candidate().revisarEm <= isoDay());
  readonly interviews = computed(() => [...this.candidate().entrevistas].sort((a, b) => b.data.localeCompare(a.data)));
  readonly keywords = computed(() => this.candidate().palavras.split(',').map((k) => k.trim()).filter(Boolean));
  readonly tabs = computed(() => [
    { id: 'curriculo' as Tab, label: 'Currículo' },
    { id: 'perfil' as Tab, label: 'Perfil' },
    ...(this.store.isAdmin() ? [{ id: 'historico' as Tab, label: 'Histórico' }] : []),
  ]);
  /** Tipo de visualização do currículo: pdf e imagem abrem na própria ficha, Word só baixa. */
  readonly kind = computed(() => {
    const name = this.candidate().arquivoId;
    return name.endsWith('.pdf') ? 'pdf' : /\.(png|jpe?g)$/.test(name) ? 'image' : 'doc';
  });
  /** O parâmetro v força o navegador a recarregar quando o arquivo é trocado. */
  readonly fileUrl = computed(() => `/api/candidates/${this.candidate().id}/file?v=${encodeURIComponent(this.candidate().arquivoId)}`);
  private readonly url = computed(() => `${this.fileUrl()}#navpanes=0&view=FitH`);
  /** Seguro: o endereço é montado só com o número do candidato e aponta para a própria API. */
  readonly frameUrl = computed(() => this.sanitizer.bypassSecurityTrustResourceUrl(this.url()));

  /** Muda a situação direto (sem janela). "motivo" só é usado ao reabrir uma admissão, e a API exige de 5 a 200 caracteres. */
  moveTo(status: string, motivo = '') {
    const c = this.candidate();
    this.busy.set(true);
    this.store.move(c, { status, motivo: motivo.trim(), obs: c.obs, autorizou: false, autorizouEm: '' })
      .finally(() => { this.busy.set(false); this.reason.set(''); });
  }
  /** Abre a janela de encerramento, que pede motivo e observação. */
  close(status: string) { this.store.modal.set({ kind: 'status', id: this.candidate().id, status }); }
  edit() { this.store.modal.set({ kind: 'profile', id: this.candidate().id }); }
  schedule() { this.store.modal.set({ kind: 'interview', id: this.candidate().id }); }

  async copy(text: string, done: string) {
    try { await navigator.clipboard.writeText(text); this.store.notify(done); }
    // Sem HTTPS o navegador não libera a área de transferência.
    catch { this.store.notify(`Não foi possível copiar. Selecione: ${text}`, true); }
  }
  /** Registra o resultado de uma entrevista. A API pode mudar a situação do cadastro sozinha, e a mensagem avisa quando isso acontece. */
  async result(i: Interview, resultado: string) {
    const c = this.candidate();
    this.busy.set(true);
    try {
      const saved = await this.store.saveInterview(c.id, { ...i, resultado });
      this.store.notify(`Resultado: ${resultado}.${saved.status !== c.status ? ' Situação: ' + saved.status + '.' : ''}`);
    } catch (e) { this.store.fail(e); }
    finally { this.busy.set(false); }
  }
  /** Troca o currículo: confere o arquivo, lê o texto do PDF no navegador (para a busca) e envia. */
  async attach(field: HTMLInputElement) {
    const file = field.files?.[0];
    field.value = '';
    if (!file) return;
    const problem = fileProblem(file);
    if (problem) return this.store.notify(problem, true);
    this.busy.set(true);
    try {
      const text = await readPdfText(file).catch(() => '');
      await this.store.upload(this.candidate().id, file, text);
      this.store.notify('Currículo anexado');
    } catch (e) { this.store.fail(e); }
    finally { this.busy.set(false); }
  }
  /** Exclusão definitiva (só administrador). A janela de confirmação já foi respondida antes de chegar aqui. */
  async remove() {
    const { id, nome } = this.candidate();
    try {
      await this.store.remove(id);
      this.store.notify(`${nome} foi excluído`);
      this.router.navigate(['/candidatos']);
    } catch (e) { this.store.fail(e); }
  }
}
