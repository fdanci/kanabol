import { PERMISSIONS } from '../../core/auth/permissions';
import { permissionGroups } from './permission-groups';

describe('permissionGroups', () => {
  const all = Object.values(PERMISSIONS);

  it('groups the permissions by area, in the order of UI spec 7.7', () => {
    const groups = permissionGroups(all);

    expect(groups.map((group) => group.title)).toEqual([
      'Utilizatori',
      'Proiecte',
      'Task-uri',
      'Rapoarte',
      'Chat',
      'Setări',
    ]);
    expect(groups.map((group) => group.permissions.map((permission) => permission.name))).toEqual([
      ['users.manage', 'roles.manage'],
      ['projects.create', 'projects.view_all', 'projects.manage', 'columns.manage'],
      ['tasks.create', 'tasks.archive'],
      ['reports.view'],
      ['chat.use', 'chat.choose_model', 'chat.costs'],
      ['settings.manage'],
    ]);
  });

  // docs/UI_UX_SPEC.md §7.7, groups 26, 28 and 33: chat.choose_model between the other two.
  it('says what chat.use, chat.choose_model and chat.costs let someone do, in a group of their own', () => {
    const chat = permissionGroups(all).find((group) => group.title === 'Chat')!;

    expect(chat.permissions).toEqual([
      {
        name: 'chat.use',
        label: 'Caută și întreabă prin chat peste toate proiectele și rapoartele',
      },
      {
        name: 'chat.choose_model',
        label:
          'Alege modelul de chat la o conversație nouă; fără ea, se folosește modelul prestabilit',
      },
      {
        name: 'chat.costs',
        label: 'Vede cât costă chat-ul și vectorizarea și limita lunară',
      },
    ]);
  });

  // docs/UI_UX_SPEC.md §7.7, group 23.
  it('says what columns.manage lets someone do, among the projects', () => {
    const projects = permissionGroups(all).find((group) => group.title === 'Proiecte')!;

    expect(
      projects.permissions.find((permission) => permission.name === 'columns.manage')?.label,
    ).toBe('Administrează coloanele board-ului, în proiectele în care e membru');
  });

  it('names every permission in Romanian', () => {
    const labels = permissionGroups(all).flatMap((group) =>
      group.permissions.map((permission) => permission.label),
    );

    expect(labels).toHaveLength(all.length);
    for (const label of labels) {
      expect(label).not.toMatch(/\./);
    }
  });

  it('leaves out the areas the API has no permission for', () => {
    const groups = permissionGroups(['reports.view']);

    expect(groups.map((group) => group.title)).toEqual(['Rapoarte']);
  });

  it('keeps a permission it does not know, under its own name, rather than hide it', () => {
    const groups = permissionGroups(['users.manage', 'boards.export']);

    expect(groups.at(-1)).toEqual({
      title: 'Altele',
      permissions: [{ name: 'boards.export', label: 'boards.export' }],
    });
  });
});
