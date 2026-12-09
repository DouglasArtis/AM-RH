import { Component, ElementRef, HostListener, computed, inject, input, numberAttribute, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Candidate, Filters, Store, cargoText, digits, initials, norm } from '../../core/store';
import { Dossier } from '../../components/dossier/dossier';

/** Trecho do currículo em volta do termo, quando ele só aparece lá. */
function snippet(c: Candidate, q: string) {
  const visible = norm([c.nome, cargoText(c), c.cidade].join(' '));
  if (!q || visible.includes(q)) return '';
  const source = [c.palavras, c.resumo, c.texto].join(' · ').replace(/\s+/g, ' ');
  const at = norm(source).indexOf(q);
  return at < 0 ? '' : `…${source.slice(Math.max(0, at - 25), at + q.length + 35).trim()}…`;
}

@Component({
  selector: 'app-candidates',
  imports: [FormsModule, RouterLink, Dossier],
  templateUrl: './candidates.html',
})
export class Candidates {
  store = inject(Store);
  private router = inject(Router);
  readonly id = input(0, { transform: (v: unknown) => numberAttribute(v, 0) });
  readonly search = viewChild<ElementRef<HTMLInputElement>>('search');
  readonly initials = initials;
  readonly f = this.store.filters;
  readonly extra = computed(() => (this.f().cargos.length ? 1 : 0) + [this.f().escolaridade, this.f().cidade].filter(Boolean).length);
  readonly more = signal(this.extra() > 0);
  readonly filtering = computed(() => Object.values(this.f()).some((v) => (Array.isArray(v) ? v.length : !!v)));
  readonly selected = computed(() => this.store.find(this.id()));
  readonly statuses = computed(() => (this.store.isReception() ? ['Novo', 'Triagem'] : this.store.options().situacoes));
  readonly results = computed(() => {
    const { q, status, cargos, escolaridade, cidade } = this.f();
    const term = norm(q.trim());
    const phone = /^[\d\s()+-]*\d[\d\s()+-]*$/.test(q) ? digits(q) : '';
    return this.store.candidates()
      .filter((c) =>
        (!status || c.status === status) && (!cargos.length || c.cargos.some((x) => cargos.includes(x))) && (!escolaridade || c.escolaridade === escolaridade) && (!cidade || c.cidade === cidade) &&
        (!term || norm([c.nome, c.telefone, c.email, cargoText(c), c.cidade, c.palavras, c.resumo, c.texto].join(' ')).includes(term) || (!!phone && digits(c.telefone).includes(phone))))
      .map((c) => ({ c, snippet: snippet(c, term) }));
  });

  readonly cargoText = cargoText;
  values(key: 'cidade') { return [...new Set(this.store.candidates().map((c) => c[key]).filter(Boolean))].sort(); }
  set(key: 'q' | 'status' | 'escolaridade' | 'cidade', value: string) { this.f.update((f) => ({ ...f, [key]: value })); }
  toggleCargo(name: string, on: boolean) { this.f.update((f) => ({ ...f, cargos: on ? [...f.cargos, name] : f.cargos.filter((x) => x !== name) })); }
  clear() { this.f.set({ q: '', status: '', cargos: [], escolaridade: '', cidade: '' } satisfies Filters); }
  openFirst() { const first = this.results()[0]; if (first) this.router.navigate(['/candidatos', first.c.id]); }

  @HostListener('document:keydown./', ['$event'])
  focusSearch(e: Event) {
    if ((e.target as HTMLElement).closest('input, textarea, select, dialog')) return;
    e.preventDefault();
    this.search()?.nativeElement.focus();
  }
}
