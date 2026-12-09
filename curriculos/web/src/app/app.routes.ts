import { Routes } from '@angular/router';
import { Agenda } from './pages/agenda/agenda';
import { Candidates } from './pages/candidates/candidates';
import { Today } from './pages/today/today';
import { Users } from './pages/users/users';

export const routes: Routes = [
  { path: 'hoje', component: Today, title: 'Hoje | A.M RH' },
  { path: 'candidatos', component: Candidates, title: 'Candidatos | A.M RH' },
  { path: 'candidatos/:id', component: Candidates, title: 'Candidato | A.M RH' },
  { path: 'agenda', component: Agenda, title: 'Agenda | A.M RH' },
  // O menu só mostra esta tela ao administrador; quem protege os dados é a API.
  { path: 'usuarios', component: Users, title: 'Usuários | A.M RH' },
  { path: '**', redirectTo: 'hoje' },
];
