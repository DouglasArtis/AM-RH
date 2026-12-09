import { Component, computed, inject } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { cargoText, EXITS, Store, TRAIL, dayLabel, isoDay, longDate, time } from '../../core/store';

@Component({
  selector: 'app-today',
  imports: [RouterLink],
  templateUrl: './today.html',
})
/** Tela "Hoje": o que espera uma ação do RH (vem de Store.pending) e as próximas entrevistas. */
export class Today {
  readonly cargoText = cargoText;
  store = inject(Store);
  private router = inject(Router);
  readonly trail = TRAIL;
  readonly exits = EXITS;
  readonly time = time;
  readonly date = longDate(isoDay());
  readonly upcoming = computed(() => {
    const groups: { day: string; label: string; items: ReturnType<Store['interviews']> }[] = [];
    for (const x of this.store.interviews()) {
      const day = x.interview.data.slice(0, 10);
      if (day < isoDay() || x.interview.resultado !== 'Aguardando') continue;
      let group = groups.find((g) => g.day === day);
      if (!group) groups.push((group = { day, label: dayLabel(day), items: [] }));
      group.items.push(x);
    }
    return groups.slice(0, 4);
  });
  count(status: string) { return this.store.candidates().filter((c) => c.status === status).length; }
  act(id: number, interviewId?: number) {
    this.router.navigate(['/candidatos', id]);
    if (interviewId) this.store.modal.set({ kind: 'interview', id, interviewId });
  }
}
