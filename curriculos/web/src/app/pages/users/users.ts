import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Account, Role, Store } from '../../core/store';
import { Modal } from '../../components/modal/modal';

@Component({
  selector: 'app-users',
  imports: [FormsModule, Modal],
  templateUrl: './users.html',
})
/** Administração de usuários (só o administrador): criar, mudar perfil, ativar ou desativar e gerar nova senha temporária. */
export class Users implements OnInit {
  store = inject(Store);
  readonly profiles: Role[] = ['Recepcionista', 'RH', 'Administrador'];
  readonly about: Record<Role, string> = {
    Recepcionista: 'Cadastra currículos e envia para triagem. Consulta somente quem está em Cadastro ou Triagem.',
    RH: 'Vê, cadastra e edita candidatos, conduz triagem, entrevistas e decisão.',
    Administrador: 'Faz tudo, inclusive excluir candidatos, ver o histórico e cuidar dos usuários.',
  };
  readonly users = signal<Account[]>([]);
  readonly form = signal<{ id: number; nome: string; login: string; perfil: Role; ativo: boolean } | null>(null);
  readonly confirming = signal<Account | null>(null);
  readonly secret = signal<{ name: string; login: string; password: string } | null>(null);
  readonly error = signal('');
  readonly formError = signal('');
  readonly busy = signal(false);

  ngOnInit() { this.load(); }
  async load() {
    this.error.set('');
    try { this.users.set(await this.store.listUsers()); }
    catch (e) { this.error.set((e as Error).message); }
  }
  open(u?: Account) {
    this.formError.set('');
    this.form.set(u ? { id: u.id, nome: u.nome, login: u.login, perfil: u.perfil, ativo: u.ativo } : { id: 0, nome: '', login: '', perfil: 'RH', ativo: true });
  }
  private async run(action: () => Promise<void>) {
    this.busy.set(true);
    this.formError.set('');
    try { await action(); await this.load(); }
    catch (e) { this.formError.set((e as Error).message); }
    finally { this.busy.set(false); }
  }
  save() {
    const f = this.form()!;
    return this.run(async () => {
      if (f.id) {
        const saved = await this.store.updateUser(f.id, f);
        this.store.user.update((me) => (me && me.login === saved.login ? { ...me, nome: saved.nome } : me));
        this.store.notify('Usuário salvo');
      } else {
        const created = await this.store.createUser(f);
        this.secret.set({ name: created.usuario.nome, login: created.usuario.login, password: created.senhaTemporaria });
      }
      this.form.set(null);
    });
  }
  reset(u: Account) {
    return this.run(async () => {
      const result = await this.store.resetPassword(u.id);
      this.confirming.set(null);
      this.secret.set({ name: u.nome, login: u.login, password: result.senhaTemporaria });
    });
  }
  /** Sem HTTPS o navegador não libera a área de transferência: a senha continua visível para anotar. */
  async copy(text: string) {
    try { await navigator.clipboard.writeText(text); this.store.notify('Senha copiada'); }
    catch { this.store.notify('Não foi possível copiar. Selecione a senha e copie.', true); }
  }
}
