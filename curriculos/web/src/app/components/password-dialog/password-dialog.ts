import { Component, ElementRef, inject, input, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Store } from '../../core/store';
import { Modal, closeModal } from '../modal/modal';

/** Troca de senha: obrigatória no primeiro acesso (tela inteira) ou voluntária (janela). */
@Component({
  selector: 'app-password',
  imports: [FormsModule, Modal, NgTemplateOutlet],
  templateUrl: './password-dialog.html',
})
/** Troca de senha. A API aplica as regras (mínimo de 10 caracteres, sem repetição, sem o nome de usuário). */
export class Password {
  store = inject(Store);
  private host = inject<ElementRef<HTMLElement>>(ElementRef);
  readonly forced = input(false);
  current = '';
  next = '';
  repeat = '';
  busy = signal(false);
  error = signal('');
  close() { closeModal(this.store, this.host); }
  async save() {
    if (this.next.length < 10) return this.error.set('A senha precisa ter pelo menos 10 caracteres.');
    if (this.next !== this.repeat) return this.error.set('As duas senhas novas não são iguais.');
    this.busy.set(true);
    this.error.set('');
    const forced = this.forced();
    try {
      await this.store.changePassword(this.current, this.next);
      this.store.notify('Senha salva');
      if (!forced) this.close();
    } catch (e) { this.error.set((e as Error).message); }
    finally { this.busy.set(false); }
  }
}
