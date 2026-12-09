import { Component, ElementRef, HostListener, OnInit, inject, input, signal } from '@angular/core';
import { FormsModule, NgForm } from '@angular/forms';
import { Router } from '@angular/router';
import { ACCEPT, Profile, Store, brDate, cargoText, digits, fileProblem, isoDay, readPdfText } from '../../core/store';
import { Modal, closeModal } from '../modal/modal';

/** Passos de um cadastro novo. */
const STEPS = ['Currículo', 'Contato', 'Vaga e perfil', 'Conferir'];
const READING = 'Lendo o arquivo…';

const blankProfile = (): Profile => ({
  nome: '', telefone: '', email: '', cidade: '', cargos: [], escolaridade: 'Médio completo', resumo: '', palavras: '',
  recebido: isoDay(), origem: 'Presencial', salario: '', disponibilidade: '', versao: 0,
});

/**
 * Janela de cadastro e edição do candidato. Um cadastro novo anda em quatro passos (Currículo, Contato, Vaga e perfil, Conferir),
 * e cada passo só libera quando os anteriores estão completos. A edição mostra tudo em uma tela só.
 * Os cargos são caixinhas: pelo menos uma precisa estar marcada. O arquivo é lido no navegador (PDF) para alimentar a busca.
 * Recursos do Angular: FormsModule com [(ngModel)] liga cada campo à variável "p"; input() recebe o id quando é edição.
 */
@Component({
  selector: 'app-profile-sheet',
  imports: [FormsModule, Modal],
  templateUrl: './profile-sheet.html',
})
export class ProfileSheet implements OnInit {
  store = inject(Store);
  private router = inject(Router);
  private host = inject<ElementRef<HTMLElement>>(ElementRef);
  readonly id = input<number>();
  readonly accept = ACCEPT;
  readonly steps = STEPS;
  readonly brDate = brDate;
  readonly step = signal(0);
  p = blankProfile();
  oldCargo = '';
  private original = '';
  private text = '';
  file = signal<File | undefined>(undefined);
  fileNote = signal('');
  over = signal(false);
  busy = signal(false);
  error = signal('');
  leaving = signal(false);

  ngOnInit() {
    const existing = this.id() ? this.store.find(this.id()!) : undefined;
    if (existing) {
      Object.assign(this.p, Object.fromEntries(Object.keys(this.p).map((key) => [key, existing[key as keyof Profile]])));
      this.p.cargos = [...existing.cargos];
      this.oldCargo = existing.cargoAntigo;
    }
    else {
      const { escolaridades, origens } = this.store.options();
      if (!escolaridades.includes(this.p.escolaridade)) this.p.escolaridade = escolaridades[0] ?? '';
      if (!origens.includes(this.p.origem)) this.p.origem = origens[0] ?? '';
    }
    this.original = JSON.stringify(this.p);
  }
  private dirty() { return !!this.file() || JSON.stringify(this.p) !== this.original; }
  @HostListener('window:beforeunload', ['$event'])
  warn(e: BeforeUnloadEvent) { if (this.dirty()) e.preventDefault(); }

  /** Caixinhas da tela: a lista ativa mais as já marcadas que foram desativadas depois. */
  cargoList() { return [...this.store.options().cargos, ...this.p.cargos.filter((x) => !this.store.options().cargos.includes(x))]; }
  toggleCargo(name: string, on: boolean) { this.p.cargos = on ? [...this.p.cargos, name] : this.p.cargos.filter((x) => x !== name); }
  readonly cargoText = () => this.p.cargos.join(', ');
  values(key: 'cidade') { return [...new Set(this.store.candidates().map((c) => c[key]).filter(Boolean))].sort(); }
  duplicate() {
    const phone = digits(this.p.telefone);
    return phone.length < 8 ? undefined : this.store.candidates().find((c) => c.id !== this.id() && digits(c.telefone) === phone);
  }
  openExisting(id: number) { closeModal(this.store, this.host); this.router.navigate(['/candidatos', id]); }

  drop(e: DragEvent) { e.preventDefault(); this.over.set(false); this.pick(e.dataTransfer?.files[0]); }
  async pick(file?: File) {
    if (!file) return;
    const problem = fileProblem(file);
    if (problem) { this.error.set(problem); return; }
    this.error.set('');
    this.file.set(file);
    this.text = '';
    this.fileNote.set(READING);
    try { this.text = await readPdfText(file); } catch { /* PDF protegido ou danificado: segue sem busca no texto */ }
    if (this.file() !== file) return;
    this.fileNote.set(this.text ? 'Texto lido. A busca vai encontrar o que está no currículo.' : 'O arquivo será anexado, mas o conteúdo não entra na busca.');
  }

  close() { if (this.dirty()) this.leaving.set(true); else this.discard(); }
  discard() { closeModal(this.store, this.host); }

  /** O que ainda falta em um passo do cadastro novo; vazio quando está completo. */
  private missing(step: number) {
    if (step === 0) return !this.file() ? 'Anexe o currículo para continuar.' : this.fileNote() === READING ? 'Aguarde a leitura do arquivo terminar.' : '';
    if (step === 1) return !this.p.nome.trim() || !/\d/.test(this.p.telefone) ? 'Preencha nome e telefone para continuar.'
      : this.p.email.trim() && !this.p.email.includes('@') ? 'Confira o e-mail.' : '';
    if (step === 2) return !this.p.cargos.length || !this.p.recebido ? 'Marque pelo menos um cargo e preencha a data de recebimento para continuar.' : '';
    return '';
  }
  /** Último passo que pode ser aberto: um passo só libera quando todos os anteriores estão completos. */
  unlocked() {
    const first = [0, 1, 2].find((i) => this.missing(i));
    return first ?? 3;
  }
  go(step: number) {
    if (step > this.unlocked()) return;
    this.error.set('');
    this.leaving.set(false);
    this.step.set(step);
    setTimeout(() => this.host.nativeElement.querySelector<HTMLElement>('.body input')?.focus());
  }

  /** Enter ou o botão principal: avança no cadastro novo; salva na edição. */
  save(form: NgForm) {
    this.leaving.set(false);
    if (this.id()) {
      if (!form.invalid) return this.update();
      form.control.markAllAsTouched();
      this.host.nativeElement.querySelector<HTMLElement>('input.ng-invalid, select.ng-invalid')?.focus();
      return this.error.set('Preencha os campos marcados com *.');
    }
    if (this.step() === 3) return this.create(true);
    const problem = this.missing(this.step());
    if (!problem) return this.go(this.step() + 1);
    form.control.markAllAsTouched();
    return this.error.set(problem);
  }

  private async update() {
    await this.submit(async () => {
      const saved = await this.store.saveProfile(this.id(), this.p);
      return { id: saved.id, message: 'Alterações salvas' };
    });
  }

  async create(send: boolean) {
    if (this.busy() || this.unlocked() < 3) return;
    await this.submit(async () => {
      const { id } = await this.store.saveProfile(undefined, this.p);
      // Daqui em diante o candidato já existe: uma falha não pode levar a cadastrar de novo.
      try { await this.store.upload(id, this.file()!, this.text); }
      catch (e) { return { id, message: `Candidato salvo, mas o currículo não foi anexado. ${(e as Error).message}`, failed: true }; }
      if (!send) return { id, message: 'Candidato salvo. Falta enviar para triagem.' };
      try { await this.store.setStatus(id, { status: 'Triagem', motivo: '', obs: '', autorizou: false, autorizouEm: '' }); }
      catch (e) { return { id, message: `Candidato salvo, mas não foi enviado para triagem. ${(e as Error).message}`, failed: true }; }
      return { id, message: 'Candidato enviado para triagem' };
    });
  }

  private async submit(action: () => Promise<{ id: number; message: string; failed?: boolean }>) {
    this.busy.set(true);
    this.error.set('');
    try {
      const { id, message, failed } = await action();
      this.store.notify(message, failed);
      closeModal(this.store, this.host);
      this.router.navigate(['/candidatos', id]);
    } catch (e) { this.error.set((e as Error).message); }
    finally { this.busy.set(false); }
  }
}
