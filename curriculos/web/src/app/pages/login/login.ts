import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Store } from '../../core/store';

@Component({
  selector: 'app-login',
  imports: [FormsModule],
  templateUrl: './login.html',
})
/** Tela de entrada. A mensagem de erro é sempre a da API, que não revela se o usuário existe. */
export class Login {
  private store = inject(Store);
  user = '';
  password = '';
  busy = signal(false);
  error = signal('');
  async enter() {
    this.busy.set(true);
    this.error.set('');
    try { await this.store.login(this.user, this.password); }
    catch (e) { this.error.set((e as Error).message); }
    finally { this.busy.set(false); }
  }
}
