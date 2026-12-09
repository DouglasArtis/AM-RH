import { Component, ElementRef, OnInit, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Interview, Store, brDate, time } from '../../core/store';
import { Modal, closeModal } from '../modal/modal';

@Component({
  selector: 'app-interview-dialog',
  imports: [FormsModule, Modal],
  templateUrl: './interview-dialog.html',
})
/** Janela para marcar uma entrevista ou registrar o resultado dela. */
export class InterviewDialog implements OnInit {
  store = inject(Store);
  private host = inject<ElementRef<HTMLElement>>(ElementRef);
  readonly id = input.required<number>();
  readonly interviewId = input<number>();
  i: Interview = { id: 0, data: '', tipo: '', quem: '', resultado: 'Aguardando', obs: '', versao: 1 };
  date = '';
  hour = '';
  private original = '';
  busy = signal(false);
  error = signal('');
  leaving = signal(false);

  ngOnInit() {
    const found = this.store.find(this.id())?.entrevistas.find((x) => x.id === this.interviewId());
    if (found) { this.i = { ...found }; this.date = found.data.slice(0, 10); this.hour = time(found.data); }
    else this.i.tipo = this.store.options().tipos[0] ?? '';
    this.original = this.snapshot();
  }
  private snapshot() { return JSON.stringify([this.i, this.date, this.hour]); }
  locked() { return ['Aprovado', 'Admitido'].includes(this.store.find(this.id())?.status ?? ''); }
  interviewers() { return [...new Set(this.store.interviews().map((x) => x.interview.quem).filter(Boolean))]; }
  /** Avisa sobre outra entrevista a menos de 30 minutos; não impede salvar. */
  conflict() {
    if (!this.date || !this.hour) return undefined;
    const when = new Date(`${this.date}T${this.hour}`).getTime();
    const hit = this.store.interviews().find((x) =>
      !(x.candidate.id === this.id() && x.interview.id === this.interviewId()) &&
      x.interview.resultado === 'Aguardando' && Math.abs(new Date(x.interview.data).getTime() - when) < 30 * 60_000);
    return hit && { name: hit.candidate.nome, time: `${time(hit.interview.data)} de ${brDate(hit.interview.data)}` };
  }
  close() { if (this.snapshot() !== this.original) this.leaving.set(true); else this.discard(); }
  discard() { closeModal(this.store, this.host); }
  async save() {
    if (!this.date || !this.hour) return this.error.set('Informe a data e a hora.');
    this.busy.set(true);
    this.error.set('');
    const before = this.store.find(this.id())?.status;
    try {
      const c = await this.store.saveInterview(this.id(), { ...this.i, data: `${this.date}T${this.hour}` });
      const moved = c.status !== before ? ` Situação: ${c.status}.` : '';
      this.store.notify((this.interviewId() ? 'Entrevista salva.' : 'Entrevista agendada.') + moved);
      this.discard();
    } catch (e) { this.error.set((e as Error).message); }
    finally { this.busy.set(false); }
  }
}
