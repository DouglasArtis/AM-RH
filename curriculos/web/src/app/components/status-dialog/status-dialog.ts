import { Component, ElementRef, OnInit, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { StatusChange, Store, isoDay } from '../../core/store';
import { Modal, closeModal } from '../modal/modal';

@Component({
  selector: 'app-status-dialog',
  imports: [FormsModule, Modal],
  templateUrl: './status-dialog.html',
})
/** Janela de mudança de situação. Pede o que cada destino exige: motivo da não admissão, observação e, em Possíveis candidatos, a data da autorização. */
export class StatusDialog implements OnInit {
  store = inject(Store);
  private host = inject<ElementRef<HTMLElement>>(ElementRef);
  readonly id = input.required<number>();
  readonly status = input.required<string>();
  readonly today = isoDay();
  change: StatusChange = { status: '', motivo: '', obs: '', autorizou: false, autorizouEm: isoDay() };
  busy = signal(false);
  error = signal('');

  ngOnInit() {
    const c = this.store.find(this.id());
    const same = c?.status === this.status();
    this.change = {
      status: this.status(), motivo: same ? c!.motivo : '', obs: same ? c!.obs : '',
      autorizou: same && c!.autorizou, autorizouEm: (same && c!.autorizouEm) || isoDay(),
    };
  }
  title() {
    return { 'Não admitido': 'Não admitir', Desistiu: 'Registrar desistência', 'Possíveis candidatos': 'Guardar como possível candidato' }[this.status()] ?? this.status();
  }
  close() { closeModal(this.store, this.host); }
  async save() {
    const c = this.store.find(this.id());
    if (!c) return this.close();
    if (this.status() === 'Não admitido' && !this.change.motivo) return this.error.set('Escolha o motivo.');
    if (this.change.motivo === 'Outro' && !this.change.obs.trim()) return this.error.set('Descreva o motivo na observação.');
    this.busy.set(true);
    await this.store.move(c, this.change);
    this.busy.set(false);
    if (!this.store.toast()?.error) this.close(); else this.error.set(this.store.toast()!.text);
  }
}
