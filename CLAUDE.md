# This repo is public

Anyone can copy what's pushed here, and it can't really be taken back. So nothing personal goes in: no names besides
Pablo, no email addresses, phone numbers or street addresses, no computer or user names in paths, no keys or passwords, and
no pictures of a real screen.

Before every commit:

- `git config user.email` has to end in `@users.noreply.github.com`. A fresh clone uses the computer's normal address, so set
  it there again: `git config user.name Pablo` and `git config user.email 107601362+msa206@users.noreply.github.com`.
- Read the whole diff: code, comments, test data, file names, pictures and the commit message. Search it for email addresses,
  home folders and anything that looks like a key. Examples are made up, like `C:\Users\someone` and `help@example.com`.

Before anything lands on GitHub, which is a push, a release, a pull request, an issue or a comment:

- Tell the owner in a few plain lines what's about to be public: what changed, the commit messages, the name and address on
  them, and anything you weren't sure about.
- Wait for a yes. One yes covers one push. `.claude/settings.json` makes Claude Code ask again at that moment. Don't work
  around it.

Never start a GitHub Actions run without asking the owner first, every time.
