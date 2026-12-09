import { Component, ElementRef, HostListener, computed, inject, signal } from '@angular/core';
import { Router, RouterLink, RouterLinkActive } from '@angular/router';
import { cargoText, EXITS, Store, TRAIL, dayLabel, isoDay, isoNow, time } from '../../core/store';

const STAGES: Record<string, { icon: string; about: string }> = {
  'Novo': { icon: 'file-earmark-plus', about: 'Currículos ainda sem triagem' },
  'Triagem': { icon: 'funnel', about: 'Perfis em análise' },
  'Entrevista agendada': { icon: 'calendar-event', about: 'Com data marcada' },
  'Entrevistado': { icon: 'chat-left-text', about: 'Aguardando decisão' },
  'Aprovado': { icon: 'check2-circle', about: 'Aguardando admissão' },
  'Admitido': { icon: 'person-check', about: 'Já fazem parte da equipe' },
  'Não admitido': { icon: 'x-circle', about: 'Com o motivo registrado' },
  'Desistiu': { icon: 'box-arrow-left', about: 'Saíram do processo' },
  'Possíveis candidatos': { icon: 'bookmark', about: 'Guardados para outras vagas' },
};

/** Barra de aviso, menu superior e painel de situações dos candidatos. */
@Component({
  selector: 'app-nav',
  imports: [RouterLink, RouterLinkActive],
  templateUrl: './nav.html',
})
export class Nav {
  readonly cargoText = cargoText;
  store = inject(Store);
  private router = inject(Router);
  private host = inject<ElementRef<HTMLElement>>(ElementRef);
  readonly stages = STAGES;
  readonly open = TRAIL.slice(0, 5);
  readonly closed = [TRAIL[5], ...EXITS];
  readonly dayLabel = dayLabel;
  readonly time = time;
  readonly panel = signal(false);
  readonly drawer = signal(false);
  readonly dark = signal(document.documentElement.getAttribute('data-bs-theme') === 'dark');

  readonly next = computed(() => this.store.interviews().find((x) => x.interview.resultado === 'Aguardando' && x.interview.data >= isoNow()));

  /** O aviso mais urgente: entrevista de hoje, depois resultado em atraso, depois o restante das pendências. */
  readonly notice = computed(() => {
    if (this.store.isReception()) return null;
    const interviews = this.store.interviews().filter((x) => x.interview.resultado === 'Aguardando');
    const now = isoNow();
    const today = interviews.filter((x) => x.interview.data >= now && x.interview.data.startsWith(isoDay()));
    if (today.length) {
      const first = today[0];
      const lead = today.length === 1 ? 'Entrevista hoje' : `${today.length} entrevistas hoje. A próxima é`;
      return { text: `${lead} às ${time(first.interview.data)} com ${first.candidate.nome}.`, action: 'Abrir ficha', link: ['/candidatos', first.candidate.id] };
    }
    const late = interviews.filter((x) => x.interview.data < now).length;
    if (late) return { text: late === 1 ? 'Há 1 entrevista sem resultado.' : `Há ${late} entrevistas sem resultado.`, action: 'Ver em Hoje', link: ['/hoje'] };
    const waiting = this.store.pending().length;
    if (waiting) return { text: waiting === 1 ? '1 pendência esperando por você.' : `${waiting} pendências esperando por você.`, action: 'Ver em Hoje', link: ['/hoje'] };
    return null;
  });

  count(status: string) { return this.store.candidates().filter((c) => c.status === status).length; }
  onCandidates() { return this.router.url.startsWith('/candidatos'); }
  close() { this.panel.set(false); this.drawer.set(false); }
  toggleDrawer() { this.drawer.update((d) => !d); this.panel.set(false); }
  show(status: string) { this.close(); this.store.show(status); }
  changePassword() { this.close(); this.store.modal.set({ kind: 'password' }); }
  create() { this.close(); this.store.modal.set({ kind: 'profile' }); }
  logout() { this.store.logout().catch((e) => this.store.fail(e)); }

  toggleTheme() {
    this.dark.update((d) => !d);
    const theme = this.dark() ? 'dark' : 'light';
    document.documentElement.setAttribute('data-bs-theme', theme);
    try { localStorage.setItem('theme', theme); } catch { /* armazenamento bloqueado: vale só nesta visita */ }
  }

  /** Esc fecha o que estiver aberto e devolve o foco ao botão que abriu. */
  @HostListener('document:keydown.escape')
  escape() {
    const selector = this.panel() ? '.stages-toggle' : this.drawer() ? '.menu-toggle' : '';
    if (!selector) return;
    if (this.panel()) this.panel.set(false); else this.drawer.set(false);
    this.host.nativeElement.querySelector<HTMLElement>(selector)?.focus();
  }

  /** Clique ou foco fora do menu fecha o painel. */
  @HostListener('document:click', ['$event'])
  @HostListener('document:focusin', ['$event'])
  outside(e: Event) {
    const inside = (e.target as HTMLElement).closest('.stages-toggle, .mega');
    if (!inside) this.panel.set(false);
  }
}
