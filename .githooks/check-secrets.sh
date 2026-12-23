#!/bin/sh
# Garde-fou : aucun fichier de configuration réelle ni secret ne part sur git (demande de l'utilisateur, 23/12/2026).
# Appelé par pre-commit (fichiers ajoutés au commit) et pre-push (fichiers des commits envoyés).
# Usage : check-secrets.sh <liste de fichiers sur l'entrée standard> ; contenu lu depuis git (argument 1 : "staged" ou un commit).
mode="$1"
bad=0
while IFS= read -r f; do
  [ -z "$f" ] && continue
  base=$(basename "$f")
  # 1. Fichiers interdits par leur nom (les modèles *.example.json et .env.example restent permis).
  case "$base" in
    *.example.json|.env.example|.env.exemple) ;;
    .env.development|.env.production)
      # Front : fichiers de build PUBLICS, permis seulement s'ils ne contiennent que des variables REACT_APP_*.
      if [ "$mode" = "staged" ]; then envc=$(git show ":$f" 2>/dev/null); else envc=$(git show "$mode:$f" 2>/dev/null); fi
      if printf '%s
' "$envc" | grep -vE '^[[:space:]]*(#|$)' | grep -qvE '^REACT_APP_[A-Z0-9_]+='; then
        echo "  ✗ variable non publique dans : $f (seules les REACT_APP_* sont permises)"; bad=1; continue
      fi ;;
    appsettings*.json|secrets.json|.env|.env.*|*.pfx|*.pem|*.key|*.p12|id_rsa*|*.keystore)
      echo "  ✗ fichier interdit : $f"; bad=1; continue ;;
  esac
  # 2. Contenu : clés et jetons reconnaissables.
  { if [ "$mode" = "staged" ]; then content=$(git show ":$f" 2>/dev/null); else content=$(git show "$mode:$f" 2>/dev/null); fi; } 2>/dev/null
  [ -z "$content" ] && continue
  if printf '%s' "$content" | grep -IqE 'sk_live_[0-9A-Za-z]{10,}|sk_test_[0-9A-Za-z]{10,}|rk_live_[0-9A-Za-z]{10,}|whsec_[0-9A-Za-z]{10,}|AKIA[0-9A-Z]{16}|AIza[0-9A-Za-z_-]{30,}|xox[baprs]-[0-9A-Za-z-]{10,}|ghp_[0-9A-Za-z]{30,}|github_pat_[0-9A-Za-z_]{30,}|sk-ant-[0-9A-Za-z_-]{20,}|sk-[A-Za-z0-9]{32,}|-----BEGIN [A-Z ]*PRIVATE KEY-----|[0-9]{8,10}:AA[0-9A-Za-z_-]{30,}|xkeysib-[0-9a-f]{20,}'; then
    echo "  ✗ secret reconnu dans : $f"; bad=1
  fi
  if printf '%s' "$content" | grep -IqiE '(Password|Pwd)=[^;"'"'"' ]{4,}' && ! printf '%s' "$f" | grep -qiE 'test|example|exemple|\.md$'; then
    echo "  ✗ mot de passe dans une chaîne de connexion : $f"; bad=1
  fi
done
if [ "$bad" -ne 0 ]; then
  echo ""
  echo "Bloqué : des secrets ou des fichiers de configuration réelle allaient partir sur git."
  echo "Retirez-les (git reset HEAD <fichier>, puis .gitignore) ; les valeurs vont dans appsettings.json (ignoré) ou les variables du serveur."
  exit 1
fi
exit 0
