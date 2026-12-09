import { Component, HostListener, effect, inject } from '@angular/core';
import { NavigationEnd, Router, RouterOutlet } from '@angular/router';
import { Store } from './core/store';
import { ProfileSheet } from './components/profile-sheet/profile-sheet';
import { StatusDialog } from './components/status-dialog/status-dialog';
import { InterviewDialog } from './components/interview-dialog/interview-dialog';
import { Login } from './pages/login/login';
import { Password } from './components/password-dialog/password-dialog';
import { Nav } from './components/nav/nav';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, Nav, Login, Password, ProfileSheet, StatusDialog, InterviewDialog],
  templateUrl: './app.html',
})
/** Raiz do aplicativo: escolhe o que mostrar (carregando, login, troca de senha ou o sistema) e trata os atalhos de teclado. */
export class App {
  store = inject(Store);
  constructor() {
    const router = inject(Router);
    // A recepção só tem a tela de candidatos.
    const keepAtCandidates = () => {
      if (this.store.isReception() && !router.url.startsWith('/candidatos')) router.navigate(['/candidatos']);
    };
    effect(keepAtCandidates);
    router.events.subscribe((e) => { if (e instanceof NavigationEnd) keepAtCandidates(); });
    this.store.start();
  }

  @HostListener('window:pagehide')
  leave() { this.store.leave(); }

  @HostListener('window:focus')
  refresh() { this.store.refresh(); }

  /** "N" abre um novo cadastro quando nenhum campo está em uso. */
  @HostListener('document:keydown', ['$event'])
  shortcut(e: KeyboardEvent) {
    const typing = (e.target as HTMLElement).closest('input, textarea, select, dialog');
    if (e.key.toLowerCase() === 'n' && !typing && !e.ctrlKey && !e.metaKey && !e.altKey && this.store.user() && !this.store.user()!.trocarSenha) {
      e.preventDefault();
      this.store.modal.set({ kind: 'profile' });
    }
  }
}
