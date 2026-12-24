# Échelle de prix premium (R064)

Souleymane, 24/12/2026 vers 05:20. **Proposition, rien n'est changé sur le site (lecture seule).** Demande : Min's (Telegram 24/12 04:43) « d'accord » sur le principe : prix qui montent régulièrement avec la taille, au moins 50 % de marge sur chaque format (R064), aucun format retiré, positionnement premium. Exemple déjà envoyé à Min's (toile carrée sans cadre) repris tel quel : 50×50 209 € · 70×70 449 € · 80×80 499 € · 100×100 559 € · 120×120 649 € · 135×135 729 €.

## Sources et méthode

- Coûts, prix actuels et plancher 50 % : `grille.md` (offre publique des 52 œuvres et conseiller admin, 24/12 03:53-03:55, 133/133 vérifiés). Ports hors UE : `ports-hors-ue.md` (CSV Printumo par pays et admin Livraison, 24/12 04:00). Rien n'a été relu sur le site pendant cette mission.
- Marge (méthode des fiches) : coût payé = (production + transport) × 1,20 ; marge = prix − 12,3 % − 1,5 % − 0,25 € − coût payé ; taux = marge / prix. Avant publicité, retours et frais fixes. France et UE (port offert).
- **Petits et moyens formats** (coût Printumo normal) : prix « premium conseillé » de `grille.md` (niveau Premium du site, courbe 0,6 : 4 fois plus grand = environ 2,3 fois plus cher). Le site sait les produire (voir « Leviers »).
- **Grands formats** (toiles à partir de 55 × 85 cm environ, 4 600 cm² : Printumo passe à un autre produit, coût × 2,5 à 3,5 et port 39,99 €) : une seule courbe par surface, tirée de l'exemple de Min's (points 449 € à 5 055 cm², 499 € à 6 610, 559 € à 10 323, 649 € à 14 860, 729 € à 18 117, entre les deux en ligne droite). Deux toiles de même surface ont donc le même prix, quelle que soit la proportion. Cadre flottant grand format = toile nue + 2,5 × le surcoût du cadre (règle « options × 2,5 » du site), et jamais sous son plancher 50 %.
- Règles appliquées à chaque ligne, vérifiées par script (0 erreur) : prix fini en 9 (au 9 le plus proche, jamais sous le minimum) ; jamais sous le plancher 50 % ni sous le prix actuel ; strictement croissant avec la surface, écart mini max(30 €, 8 %) entre deux tailles (10 € entre deux tailles presque identiques comme 30 × 40 et 30,5 × 40,6, 20 € sous 10 % d'écart de surface) ; cadre flottant ≥ toile nue + 40 €.
- Une seule correction manuelle : toile cadre flottant 1:1 100 × 100 relevée de 669 à **709 €**, sinon elle était moins chère que le 2:1 127 × 63,5 encadré (699 €) qui est plus petit (coût du cadre panoramique plus élevé).

## En bref

- **133 combinaisons** format + finition (8 proportions), **Toutes montent** (aucune baisse) : hausse moyenne +44 % (+134 € en moyenne),
- Marge France de **50,2 %** (mini) à 66,5 % (maxi). Prix d'entrée : **79 €** (toile sans cadre 20 × 20 et 20 × 25), aujourd'hui 39 €.
- Le saut entre le dernier moyen format et le premier grand format (par exemple toile carrée 50 × 50 209 € → 70 × 70 449 €) vient du coût Printumo (toile 70 × 70 : 160,56 € payés contre 42,12 € pour le 50 × 50) : il est déjà dans l'exemple validé. Le seul moyen de l'adoucir serait de monter les moyens formats (50 × 50 vers 269-299 €) ; je ne le propose pas sans l'avis de Min's.
- Cohérence entre proportions : à surface égale (± 10 %), les prix diffèrent de 16 % au plus (cadre flottant 55,9 × 83,8 489 € contre carré 71 × 71 569 €, coût du cadre carré plus élevé), de 7 % au plus pour la toile nue ; aucune inversion (un format nettement plus grand n'est jamais moins cher, toutes proportions confondues).
- Le site sait porter **61 prix sur 133** avec ses leviers actuels ; les **72 autres** (grands formats, et les deux papiers encadrés 3:4 de taille presque identique) demandent un petit développement (voir « Ce qu'il faut développer »).

## Japon · Deux silences (format de référence de la fiche)

| Œuvre | Proportion | Format de référence | Prix validé le 24/12 01:08 | Échelle premium | Marge |
|---|---|---|---|---|---|
| L'Aube lavée | 1:1 | Papier encadré 50 × 50 | 159 € | **259 €** | 61,0 % |
| L'Étang gelé | 1:1 | Papier encadré 50 × 50 | 159 € | **259 €** | 61,0 % |
| La Maison de la vallée | 3:2 | Papier encadré 30,5 × 20,3 | 89 € | **119 €** | 54,3 % |
| Le Carrefour | 3:4 | Papier encadré 30 × 40 | 139 € | **169 €** | 62,6 % |
| Le Dernier Kaki | 4:5 | Papier encadré 40 × 50 | 179 € | **229 €** | 59,6 % |
| Le Pin sous la neige | 2:1 | Toile sans cadre 50,8 × 25,4 | 109 € | **139 €** | 61,1 % |
| Le Pont dans la brume | 4:3 | Papier encadré 40 × 30 | 139 € | **169 €** | 62,6 % |
| Le Torrent noir | 3:4 | Papier encadré 30 × 40 | 139 € | **169 €** | 62,6 % |
| Les Toits sous l'averse | 3:2 | Papier encadré 30,5 × 20,3 | 89 € | **119 €** | 54,3 % |

## Échelles par proportion et par finition

Colonne « Site » : **oui** = le site le produit avec ses leviers actuels (prix de départ + plancher), à ± 10 € d'arrondi près ; **à dév.** = il faut la grille par format (le site donnerait la valeur entre parenthèses).

### 1:1 carré

**Papier encadré (4 cadres, même prix)**

| Format (cm) | Surface | Prix actuel | **Échelle premium** | Écart avec la taille précédente | Marge FR | Coût payé | Site |
|---|---|---|---|---|---|---|---|
| 50 × 50 | 2500 cm² | 159 € | **259 €** | (entrée) | 61,0 % | 65,03 € | oui |
| 70 × 70 | 4900 cm² | 239 € | **389 €** | +130 € (+50 %) | 58,2 % | 108,59 € | oui |
| 100 × 100 | 10000 cm² | 369 € | **679 €** | +290 € (+75 %) | 50,4 % | 242,99 € | oui |

**Toile sans cadre**

| Format (cm) | Surface | Prix actuel | **Échelle premium** | Écart avec la taille précédente | Marge FR | Coût payé | Site |
|---|---|---|---|---|---|---|---|
| 20,3 × 20,3 | 412 cm² | 39 € | **79 €** | (entrée) | 51,4 % | 27,24 € | oui |
| 30,5 × 30,5 | 930 cm² | 69 € | **119 €** | +40 € (+51 %) | 60,7 % | 30,06 € | oui |
| 50,8 × 50,8 | 2581 cm² | 119 € | **209 €** | +90 € (+76 %) | 65,9 % | 42,12 € | oui |
| 71,1 × 71,1 | 5055 cm² | 209 € | **449 €** | +240 € (+115 %) | 50,4 % | 160,56 € | oui |
| 81,3 × 81,3 | 6610 cm² | 219 € | **499 €** | +50 € (+11 %) | 53,6 % | 162,36 € | à dév. (459 €) |
| 101,6 × 101,6 | 10323 cm² | 279 € | **559 €** | +60 € (+12 %) | 56,7 % | 164,52 € | à dév. (479 €) |
| 121,9 × 121,9 | 14860 cm² | 349 € | **649 €** | +90 € (+16 %) | 57,9 % | 183,48 € | à dév. (599 €) |
| 134,6 × 134,6 | 18117 cm² | 409 € | **729 €** | +80 € (+12 %) | 60,4 % | 188,16 € | à dév. (669 €) |

**Toile cadre flottant (4 cadres, même prix)**

| Format (cm) | Surface | Prix actuel | **Échelle premium** | Écart avec la taille précédente | Marge FR | Coût payé | Site |
|---|---|---|---|---|---|---|---|
| 20,3 × 20,3 | 412 cm² | 79 € | **129 €** | (entrée) | 52,1 % | 43,68 € | oui |
| 30,5 × 30,5 | 930 cm² | 129 € | **169 €** | +40 € (+31 %) | 53,0 % | 55,93 € | oui |
| 50,8 × 50,8 | 2581 cm² | 239 € | **309 €** | +140 € (+83 %) | 57,9 % | 87,11 € | oui |
| 71,1 × 71,1 | 5055 cm² | 289 € | **569 €** | +260 € (+84 %) | 50,5 % | 203,04 € | oui |
| 81,3 × 81,3 | 6610 cm² | 319 € | **619 €** | +50 € (+9 %) | 53,1 % | 204,48 € | à dév. (569 €) |
| 101,6 × 101,6 | 10323 cm² | 399 € | **709 €** | +90 € (+15 %) | 56,6 % | 209,76 € | à dév. (589 €) |
| 121,9 × 121,9 | 14860 cm² | 499 € | **769 €** | +60 € (+8 %) | 54,5 % | 243,24 € | à dév. (719 €) |
| 134,6 × 134,6 | 18117 cm² | 579 € | **869 €** | +100 € (+13 %) | 56,7 % | 255,72 € | à dév. (809 €) |

### 2:3 portrait et 3:2 paysage (mêmes prix, format retourné)

**Papier encadré (4 cadres, même prix)**

| Format (cm) | Surface | Prix actuel | **Échelle premium** | Écart avec la taille précédente | Marge FR | Coût payé | Site |
|---|---|---|---|---|---|---|---|
| 20,3 × 30,5 / 30,5 × 20,3 | 619 cm² | 89 € | **119 €** | (entrée) | 54,3 % | 37,67 € | oui |
| 61 × 91,4 / 91,4 × 61 | 5575 cm² | 329 € | **419 €** | +300 € (+252 %) | 57,5 % | 120,10 € | oui |

**Toile sans cadre**

| Format (cm) | Surface | Prix actuel | **Échelle premium** | Écart avec la taille précédente | Marge FR | Coût payé | Site |
|---|---|---|---|---|---|---|---|
| 20,3 × 30,5 / 30,5 × 20,3 | 619 cm² | 69 € | **89 €** | (entrée) | 55,2 % | 27,31 € | oui |
| 30,5 × 45,7 / 45,7 × 30,5 | 1394 cm² | 109 € | **149 €** | +60 € (+67 %) | 64,0 % | 32,86 € | oui |
| 40,6 × 61 / 61 × 40,6 | 2477 cm² | 159 € | **209 €** | +60 € (+40 %) | 66,4 % | 41,14 € | oui |
| 50,8 × 76,2 / 76,2 × 50,8 | 3871 cm² | 199 € | **269 €** | +60 € (+29 %) | 66,0 % | 54,16 € | oui |
| 55,9 × 83,8 / 83,8 × 55,9 | 4684 cm² | 229 € | **439 €** | +170 € (+63 %) | 54,9 % | 137,16 € | à dév. (389 €) |
| 61 × 91,4 / 91,4 × 61 | 5575 cm² | 249 € | **479 €** | +40 € (+9 %) | 56,2 % | 143,44 € | à dév. (399 €) |
| 71,1 × 106,7 / 106,7 × 71,1 | 7586 cm² | 309 € | **519 €** | +40 € (+8 %) | 55,4 % | 159,49 € | à dév. (449 €) |
| 81,3 × 121,9 / 121,9 × 81,3 | 9910 cm² | 359 € | **569 €** | +50 € (+10 %) | 57,3 % | 164,41 € | à dév. (469 €) |
| 101,6 × 152,4 / 152,4 × 101,6 | 15484 cm² | 469 € | **669 €** | +100 € (+18 %) | 59,0 % | 181,40 € | à dév. (609 €) |

**Toile cadre flottant (4 cadres, même prix)**

| Format (cm) | Surface | Prix actuel | **Échelle premium** | Écart avec la taille précédente | Marge FR | Coût payé | Site |
|---|---|---|---|---|---|---|---|
| 20,3 × 30,5 / 30,5 × 20,3 | 619 cm² | 119 € | **139 €** | (entrée) | 51,8 % | 47,50 € | oui |
| 30,5 × 45,7 / 45,7 × 30,5 | 1394 cm² | 179 € | **209 €** | +70 € (+50 %) | 56,6 % | 61,55 € | oui |
| 40,6 × 61 / 61 × 40,6 | 2477 cm² | 239 € | **279 €** | +70 € (+33 %) | 59,3 % | 74,92 € | oui |
| 50,8 × 76,2 / 76,2 × 50,8 | 3871 cm² | 309 € | **359 €** | +80 € (+29 %) | 59,5 % | 95,77 € | oui |
| 55,9 × 83,8 / 83,8 × 55,9 | 4684 cm² | 289 € | **489 €** | +130 € (+36 %) | 53,1 % | 161,69 € | à dév. (449 €) |
| 61 × 91,4 / 91,4 × 61 | 5575 cm² | 349 € | **559 €** | +70 € (+14 %) | 53,6 % | 181,90 € | à dév. (509 €) |
| 71,1 × 106,7 / 106,7 × 71,1 | 7586 cm² | 449 € | **639 €** | +80 € (+14 %) | 52,1 % | 217,75 € | à dév. (609 €) |
| 81,3 × 121,9 / 121,9 × 81,3 | 9910 cm² | 509 € | **699 €** | +60 € (+9 %) | 54,0 % | 224,95 € | à dév. (629 €) |
| 101,6 × 152,4 / 152,4 × 101,6 | 15484 cm² | 659 € | **829 €** | +130 € (+19 %) | 54,8 % | 259,68 € | à dév. (779 €) |

### 3:4 portrait et 4:3 paysage (mêmes prix)

**Papier encadré (4 cadres, même prix)**

| Format (cm) | Surface | Prix actuel | **Échelle premium** | Écart avec la taille précédente | Marge FR | Coût payé | Site |
|---|---|---|---|---|---|---|---|
| 30 × 40 / 40 × 30 | 1200 cm² | 139 € | **169 €** | (entrée) | 62,6 % | 39,59 € | oui |
| 30,5 × 40,6 / 40,6 × 30,5 | 1238 cm² | 139 € | **179 €** | +10 € (+6 %) | 63,9 % | 39,59 € | à dév. (169 €) |
| 45,7 × 61 / 61 × 45,7 | 2788 cm² | 229 € | **279 €** | +100 € (+56 %) | 60,7 % | 70,79 € | oui |

**Toile sans cadre**

| Format (cm) | Surface | Prix actuel | **Échelle premium** | Écart avec la taille précédente | Marge FR | Coût payé | Site |
|---|---|---|---|---|---|---|---|
| 30,5 × 40,6 / 40,6 × 30,5 | 1238 cm² | 109 € | **139 €** | (entrée) | 63,8 % | 30,91 € | oui |
| 38,1 × 50,8 / 50,8 × 38,1 | 1935 cm² | 149 € | **179 €** | +40 € (+29 %) | 66,5 % | 35,00 € | oui |
| 53,3 × 71,1 / 71,1 × 53,3 | 3790 cm² | 219 € | **269 €** | +90 € (+50 %) | 65,9 % | 54,47 € | oui |
| 61 × 81,3 / 81,3 × 61 | 4959 cm² | 249 € | **449 €** | +180 € (+67 %) | 52,8 % | 149,51 € | à dév. (419 €) |
| 68,6 × 91,4 / 91,4 × 68,6 | 6270 cm² | 289 € | **489 €** | +40 € (+9 %) | 54,7 % | 153,71 € | à dév. (429 €) |
| 76,2 × 101,6 / 101,6 × 76,2 | 7742 cm² | 329 € | **529 €** | +40 € (+8 %) | 56,7 % | 155,78 € | à dév. (439 €) |
| 106,7 × 142,2 / 142,2 × 106,7 | 15173 cm² | 489 € | **659 €** | +130 € (+25 %) | 58,4 % | 182,77 € | à dév. (609 €) |
| 121,9 × 162,6 / 162,6 × 121,9 | 19821 cm² | 579 € | **769 €** | +110 € (+17 %) | 60,1 % | 200,59 € | à dév. (709 €) |

**Toile cadre flottant (4 cadres, même prix)**

| Format (cm) | Surface | Prix actuel | **Échelle premium** | Écart avec la taille précédente | Marge FR | Coût payé | Site |
|---|---|---|---|---|---|---|---|
| 30,5 × 40,6 / 40,6 × 30,5 | 1238 cm² | 189 € | **199 €** | (entrée) | 54,8 % | 62,27 € | oui |
| 38,1 × 50,8 / 50,8 × 38,1 | 1935 cm² | 239 € | **259 €** | +60 € (+30 %) | 58,4 % | 71,63 € | oui |
| 53,3 × 71,1 / 71,1 × 53,3 | 3790 cm² | 339 € | **359 €** | +100 € (+39 %) | 57,9 % | 101,20 € | oui |
| 61 × 81,3 / 81,3 × 61 | 4959 cm² | 359 € | **539 €** | +180 € (+50 %) | 50,2 % | 193,74 € | oui |
| 68,6 × 91,4 / 91,4 × 68,6 | 6270 cm² | 409 € | **589 €** | +50 € (+9 %) | 51,8 % | 202,42 € | à dév. (569 €) |
| 76,2 × 101,6 / 101,6 × 76,2 | 7742 cm² | 479 € | **659 €** | +70 € (+12 %) | 53,1 % | 217,55 € | à dév. (609 €) |
| 106,7 × 142,2 / 142,2 × 106,7 | 15173 cm² | 689 € | **829 €** | +170 € (+26 %) | 54,4 % | 262,99 € | à dév. (769 €) |
| 121,9 × 162,6 / 162,6 × 121,9 | 19821 cm² | 829 € | **969 €** | +140 € (+17 %) | 55,3 % | 298,91 € | à dév. (909 €) |

### 4:5 portrait et 5:4 paysage (mêmes prix)

**Papier encadré (4 cadres, même prix)**

| Format (cm) | Surface | Prix actuel | **Échelle premium** | Écart avec la taille précédente | Marge FR | Coût payé | Site |
|---|---|---|---|---|---|---|---|
| 40 × 50 / 50 × 40 | 2000 cm² | 179 € | **229 €** | (entrée) | 59,6 % | 60,71 € | oui |

**Toile sans cadre**

| Format (cm) | Surface | Prix actuel | **Échelle premium** | Écart avec la taille précédente | Marge FR | Coût payé | Site |
|---|---|---|---|---|---|---|---|
| 20,3 × 25,4 / 25,4 × 20,3 | 516 cm² | 59 € | **79 €** | (entrée) | 53,1 % | 25,88 € | oui |
| 50,8 × 63,5 / 63,5 × 50,8 | 3226 cm² | 189 € | **239 €** | +160 € (+203 %) | 62,6 % | 56,04 € | oui |
| 61 × 76,2 / 76,2 × 61 | 4648 cm² | 229 € | **439 €** | +200 € (+84 %) | 53,8 % | 142,13 € | à dév. (399 €) |
| 81,3 × 101,6 / 101,6 × 81,3 | 8260 cm² | 319 € | **529 €** | +90 € (+21 %) | 57,6 % | 150,86 € | à dév. (419 €) |
| 101,6 × 127 / 127 × 101,6 | 12903 cm² | 419 € | **609 €** | +80 € (+15 %) | 57,9 % | 172,28 € | à dév. (549 €) |
| 121,9 × 152,4 / 152,4 × 121,9 | 18578 cm² | 519 € | **739 €** | +130 € (+21 %) | 60,6 % | 188,98 € | à dév. (679 €) |

**Toile cadre flottant (4 cadres, même prix)**

| Format (cm) | Surface | Prix actuel | **Échelle premium** | Écart avec la taille précédente | Marge FR | Coût payé | Site |
|---|---|---|---|---|---|---|---|
| 20,3 × 25,4 / 25,4 × 20,3 | 516 cm² | 119 € | **139 €** | (entrée) | 51,7 % | 47,71 € | oui |
| 50,8 × 63,5 / 63,5 × 50,8 | 3226 cm² | 289 € | **329 €** | +190 € (+137 %) | 56,8 % | 96,34 € | oui |
| 61 × 76,2 / 76,2 × 61 | 4648 cm² | 339 € | **529 €** | +200 € (+61 %) | 50,9 % | 186,35 € | à dév. (519 €) |
| 81,3 × 101,6 / 101,6 × 81,3 | 8260 cm² | 469 € | **649 €** | +120 € (+23 %) | 53,7 % | 210,42 € | à dév. (589 €) |
| 101,6 × 127 / 127 × 101,6 | 12903 cm² | 609 € | **769 €** | +120 € (+18 %) | 53,9 % | 248,24 € | à dév. (709 €) |
| 121,9 × 152,4 / 152,4 × 121,9 | 18578 cm² | 739 € | **919 €** | +150 € (+20 %) | 56,1 % | 275,99 € | à dév. (859 €) |

### 2:1 panoramique (toile seule)

**Toile sans cadre**

| Format (cm) | Surface | Prix actuel | **Échelle premium** | Écart avec la taille précédente | Marge FR | Coût payé | Site |
|---|---|---|---|---|---|---|---|
| 50,8 × 25,4 | 1290 cm² | 109 € | **139 €** | (entrée) | 61,1 % | 34,62 € | oui |
| 101,6 × 50,8 | 5161 cm² | 249 € | **449 €** | +310 € (+223 %) | 54,0 % | 144,20 € | à dév. (409 €) |
| 121,9 × 61 | 7436 cm² | 309 € | **509 €** | +60 € (+13 %) | 55,8 % | 154,32 € | à dév. (429 €) |
| 127 × 63,5 | 8064 cm² | 339 € | **529 €** | +20 € (+4 %) | 56,3 % | 158,16 € | à dév. (439 €) |
| 152,4 × 76,2 | 11613 cm² | 409 € | **589 €** | +60 € (+11 %) | 54,6 % | 186,00 € | à dév. (519 €) |

**Toile cadre flottant (4 cadres, même prix)**

| Format (cm) | Surface | Prix actuel | **Échelle premium** | Écart avec la taille précédente | Marge FR | Coût payé | Site |
|---|---|---|---|---|---|---|---|
| 50,8 × 25,4 | 1290 cm² | 179 € | **199 €** | (entrée) | 55,2 % | 61,38 € | oui |
| 101,6 × 50,8 | 5161 cm² | 349 € | **529 €** | +330 € (+166 %) | 51,4 % | 184,09 € | à dév. (519 €) |
| 121,9 × 61 | 7436 cm² | 429 € | **609 €** | +80 € (+15 %) | 53,2 % | 200,88 € | à dév. (559 €) |
| 127 × 63,5 | 8064 cm² | 539 € | **699 €** | +90 € (+15 %) | 52,0 % | 238,56 € | à dév. (669 €) |
| 152,4 × 76,2 | 11613 cm² | 559 € | **759 €** | +60 € (+9 %) | 53,9 % | 244,80 € | à dév. (679 €) |

## Leviers du site : ce qu'ils savent faire

Rappel (relevé en lecture le 24/12, `grille.md`) : le prix d'un format = prix de départ de l'œuvre × courbe de marché 0,6 + options × 2,5, arrondi au 9 le plus proche, jamais sous le plancher de marge du serveur. Il n'existe aucun prix par format.

1. **Plancher de marge du serveur → 50 %** (réglage serveur, Minamba, contrôle d'Omar). Indispensable : il garantit R064 sur tous les formats et quand les coûts Printumo changent (import du lundi 04:00). Arrondi à vérifier : au 9 **supérieur**.
2. **Prix de départ par œuvre** (52 œuvres, 8 valeurs) : 2:3 et 3:2 **119 €** (papier encadré 30,5 × 20,3) ; 3:4 et 4:3 **169 €** (papier encadré 30 × 40) ; 4:5 et 5:4 **229 €** (papier encadré 40 × 50) ; 1:1 **259 €** (papier encadré 50 × 50) ; 2:1 **139 €** (toile 50 × 25). Il donne les petits et moyens formats de l'échelle. Outil : il manque `outils/site/prix_depart.py` (PUT du seul champ prix, relecture de l'offre publique, sous `journal/publier.verrou`) ; sinon l'admin Œuvre à la main, 52 fois.
3. **Options × 2,5** : à garder. Il donne le cadre flottant des petits et moyens formats (+40 à +100 €) ; sur les grands formats, c'est le plancher du cadre qui l'emporte.

Avec ces trois leviers seuls, le site affiche la colonne entre parenthèses : **61/133 prix conformes à l'échelle**, les grands formats restent au plancher, donc irréguliers (toile carrée 449 / 459 / 479 / 599 / 669 €, deux écarts de 10 et 20 €) et les papiers encadrés 30 × 40 et 30,5 × 40,6 au même prix (169 €), ce que Min's ne veut pas. C'est une étape intermédiaire acceptable (R064 tenu partout), pas l'échelle.

## Ce qu'il faut développer (Minamba, puis Omar, puis Adam)

**Une grille de prix par format, commune à toutes les œuvres d'une même proportion** (c'est déjà le cas en pratique : les 52 œuvres d'une proportion ont les mêmes prix).

- Table additive `PriceLadder` (proportion, orientation, support, finition, largeur, hauteur, prix TTC, date, auteur) : une migration qui n'ajoute rien de supprimé ni de modifié, donc sous R060 si Omar la valide et après sauvegarde vérifiée. 133 lignes, chargées depuis cette échelle (fichier CSV produit par script).
- Moteur de prix : si une ligne existe pour (proportion, format, finition), son prix est utilisé ; sinon, calcul actuel. Le même prix partout : offre publique, panier, commande Stripe, conseiller admin, fiches.
- Garde-fous à l'enregistrement (refus avec message) : prix sous le plancher 50 % (coût du jour) ; prix pas strictement supérieur à la taille précédente de la même famille ; cadre flottant ≤ toile nue de même taille ; prix ne finissant pas en 9. Historique des changements.
- Import Printumo du lundi : si un coût monte et qu'un prix de la grille passe sous 50 %, le prix est relevé au 9 supérieur du plancher (jamais baissé tout seul) et Min's est prévenu sur Telegram.
- Admin Tarifs : un onglet « Échelle » par proportion (lecture, modification ligne à ligne, import CSV). Tests : un test par garde-fou, l'exemple carré 209 / 449 / 499 / 559 / 649 / 729, panier et Stripe au prix de la grille.
- Option à trancher par Min's : un coefficient par œuvre (par exemple × 1,1 pour une pièce phare) appliqué à la grille ; non nécessaire au départ.

## Hors UE : suppléments de port sur l'échelle premium (US, CA, AU)

Méthode de `ports-hors-ue.md`, recalculée sur les prix de l'échelle : recette = prix de l'œuvre + port payé ; coût payé = (fabrication du pays + port Printumo) × 1,20 ; supplément = ce qu'il faut ajouter au port actuel pour atteindre 50 %. Règle à saisir dans l'admin Livraison : « Coût + marge en % » avec l'arrondi 1 € (prix client = coût × (1 + marge) × 1,20, arrondi à l'euro supérieur ; vérifié par script pour chaque ligne). Pour une ligne qui sert plusieurs formats ou proportions, le calcul prend le prix le plus bas. Les lignes hors des tableaux passent déjà 50 % au prix plancher, donc aussi à l'échelle (plus chère) : elles restent à la règle actuelle.

### États-Unis (US)

- 45 lignes qui étaient sous 50 % au prix plancher : **14 à relever** (port ≤ 150 €), **11 sans supplément** désormais (l'échelle suffit), **20 au-delà de 150 €** (port nécessaire, supplément compris ; restent désactivées).

| Ligne (admin) | Formats | Prix œuvre (échelle) | Fabrication | Port coût HT | Port actuel | **Supplément** | **Nouveau port TTC** | **Règle : coût + marge %** | Marge après | Port proposé avant (plancher) |
|---|---|---|---|---|---|---|---|---|---|---|
| toile-20x20 | 1:1 20,3 × 20,3 | 79 € | 29,38 € | 15,92 € | 23 € | **+49 €** | **72 €** | **276,88 %**, arrondi 1 € | 50,0 % | 72 € |
| toile-25x20 | 4:5 20,3 × 25,4, 5:4 25,4 × 20,3 | 79 € | 34,79 € | 15,92 € | 23 € | **+67 €** | **90 €** | **371,10 %**, arrondi 1 € | 50,0 % | 90 € |
| toile-30x20 | 2:3 20,3 × 30,5, 3:2 30,5 × 20,3 | 89 € | 34,79 € | 15,92 € | 23 € | **+57 €** | **80 €** | **318,76 %**, arrondi 1 € | 50,0 % | 90 € |
| toile-30x30 | 1:1 30,5 × 30,5 | 119 € | 30,93 € | 15,92 € | 23 € | **+14 €** | **37 €** | **93,67 %**, arrondi 1 € | 50,0 % | 67 € |
| toile-45x30 | 2:3 30,5 × 45,7, 3:2 45,7 × 30,5 | 149 € | 37,88 € | 15,92 € | 23 € | **+8 €** | **31 €** | **62,26 %**, arrondi 1 € | 50,2 % | 71 € |
| toile-50x25 | 2:1 50,8 × 25,4 | 139 € | 37,88 € | 15,92 € | 23 € | **+18 €** | **41 €** | **114,61 %**, arrondi 1 € | 50,2 % | 71 € |
| toile-cadre-20x20 | 1:1 20,3 × 20,3 | 129 € | 32,47 € | 15,92 € | 23 € | **+10 €** | **33 €** | **72,73 %**, arrondi 1 € | 50,2 % | 33 € |
| toile-cadre-25x20 | 4:5 20,3 × 25,4, 5:4 25,4 × 20,3 | 139 € | 44,84 € | 15,92 € | 23 € | **+41 €** | **64 €** | **235,00 %**, arrondi 1 € | 50,2 % | 64 € |
| toile-cadre-30x20 | 2:3 20,3 × 30,5, 3:2 30,5 × 20,3 | 139 € | 46,39 € | 15,92 € | 23 € | **+46 €** | **69 €** | **261,18 %**, arrondi 1 € | 50,1 % | 69 € |
| toile-cadre-30x30 | 1:1 30,5 × 30,5 | 169 € | 43,30 € | 15,92 € | 23 € | **+5 €** | **28 €** | **46,56 %**, arrondi 1 € | 50,0 % | 38 € |
| toile-cadre-40x30 | 3:4 30,5 × 40,6, 4:3 40,6 × 30,5 | 199 € | 53,35 € | 15,92 € | 23 € | **+9 €** | **32 €** | **67,50 %**, arrondi 1 € | 50,1 % | 42 € |
| toile-cadre-45x30 | 2:3 30,5 × 45,7, 3:2 45,7 × 30,5 | 209 € | 55,67 € | 15,92 € | 23 € | **+7 €** | **30 €** | **57,03 %**, arrondi 1 € | 50,2 % | 60 € |
| toile-cadre-50x25 | 2:1 50,8 × 25,4 | 199 € | 54,12 € | 15,92 € | 23 € | **+11 €** | **34 €** | **77,97 %**, arrondi 1 € | 50,0 % | 54 € |
| toile-cadre-65x50 | 4:5 50,8 × 63,5, 5:4 63,5 × 50,8 | 329 € | 80,41 € | 33,45 € | 49 € | **+1 €** | **50 €** | **24,56 %**, arrondi 1 € | 50,1 % | 90 € |

Sans supplément (règle actuelle gardée) : papier-cadre-50x50 (57,3 % au port actuel), toile-40x30 (50,3 % au port actuel), toile-50x40 (51,8 % au port actuel), toile-50x50 (58,3 % au port actuel), toile-60x40 (55,9 % au port actuel), toile-65x50 (54,1 % au port actuel), toile-70x55 (55,4 % au port actuel), toile-75x50 (56,0 % au port actuel), toile-cadre-60x40 (53,7 % au port actuel), toile-cadre-70x55 (51,3 % au port actuel), toile-cadre-75x50 (51,7 % au port actuel).

Restent désactivées (port nécessaire > 150 €) : toile-100x100 (285 €), toile-120x120 (259 €), toile-120x80 (283 €), toile-125x100 (714 €), toile-135x135 (642 €), toile-140x105 (252 €), toile-150x100 (234 €), toile-150x120 (635 €), toile-150x75 (330 €), toile-165x120 (646 €), toile-cadre-100x100 (269 €), toile-cadre-120x120 (324 €), toile-cadre-120x80 (340 €), toile-cadre-125x100 (784 €), toile-cadre-135x135 (712 €), toile-cadre-140x105 (325 €), toile-cadre-150x100 (315 €), toile-cadre-150x120 (726 €), toile-cadre-150x75 (339 €), toile-cadre-165x120 (746 €).

### Canada (CA)

- 65 lignes qui étaient sous 50 % au prix plancher : **20 à relever** (port ≤ 150 €), **23 sans supplément** désormais (l'échelle suffit), **22 au-delà de 150 €** (port nécessaire, supplément compris ; restent désactivées).

| Ligne (admin) | Formats | Prix œuvre (échelle) | Fabrication | Port coût HT | Port actuel | **Supplément** | **Nouveau port TTC** | **Règle : coût + marge %** | Marge après | Port proposé avant (plancher) |
|---|---|---|---|---|---|---|---|---|---|---|
| papier-cadre-100x100 | 1:1 100 × 100 | 679 € | 176,00 € | 63,99 € | 93 € | **+25 €** | **118 €** | **53,66 %**, arrondi 1 € | 50,0 % | 118 € |
| papier-cadre-30.5x20.3 | 2:3 20,3 × 30,5, 3:2 30,5 × 20,3 | 119 € | 22,40 € | 29,49 € | 43 € | **+11 €** | **54 €** | **52,59 %**, arrondi 1 € | 50,1 % | 64 € |
| toile-20x20 | 1:1 20,3 × 20,3 | 79 € | 29,38 € | 24,00 € | 35 € | **+64 €** | **99 €** | **243,75 %**, arrondi 1 € | 50,1 % | 99 € |
| toile-25x20 | 4:5 20,3 × 25,4, 5:4 25,4 × 20,3 | 79 € | 34,79 € | 24,00 € | 35 € | **+82 €** | **117 €** | **306,25 %**, arrondi 1 € | 50,1 % | 117 € |
| toile-30x20 | 2:3 20,3 × 30,5, 3:2 30,5 × 20,3 | 89 € | 34,79 € | 24,00 € | 35 € | **+72 €** | **107 €** | **271,52 %**, arrondi 1 € | 50,1 % | 117 € |
| toile-30x30 | 1:1 30,5 × 30,5 | 119 € | 30,93 € | 24,00 € | 35 € | **+29 €** | **64 €** | **122,22 %**, arrondi 1 € | 50,0 % | 94 € |
| toile-40x30 | 3:4 30,5 × 40,6, 4:3 40,6 × 30,5 | 139 € | 37,11 € | 24,00 € | 35 € | **+30 €** | **65 €** | **125,69 %**, arrondi 1 € | 50,1 % | 95 € |
| toile-45x30 | 2:3 30,5 × 45,7, 3:2 45,7 × 30,5 | 149 € | 37,88 € | 24,00 € | 35 € | **+22 €** | **57 €** | **97,91 %**, arrondi 1 € | 50,0 % | 97 € |
| toile-50x25 | 2:1 50,8 × 25,4 | 139 € | 37,88 € | 24,00 € | 35 € | **+32 €** | **67 €** | **132,63 %**, arrondi 1 € | 50,0 % | 97 € |
| toile-50x40 | 3:4 38,1 × 50,8, 4:3 50,8 × 38,1 | 179 € | 41,75 € | 24,00 € | 35 € | **+5 €** | **40 €** | **38,88 %**, arrondi 1 € | 50,1 % | 70 € |
| toile-cadre-20x20 | 1:1 20,3 × 20,3 | 129 € | 32,47 € | 24,00 € | 35 € | **+24 €** | **59 €** | **104,86 %**, arrondi 1 € | 50,0 % | 59 € |
| toile-cadre-25x20 | 4:5 20,3 × 25,4, 5:4 25,4 × 20,3 | 139 € | 44,84 € | 24,00 € | 35 € | **+55 €** | **90 €** | **212,50 %**, arrondi 1 € | 50,0 % | 90 € |
| toile-cadre-30x20 | 2:3 20,3 × 30,5, 3:2 30,5 × 20,3 | 139 € | 46,39 € | 24,00 € | 35 € | **+61 €** | **96 €** | **233,33 %**, arrondi 1 € | 50,1 % | 96 € |
| toile-cadre-30x30 | 1:1 30,5 × 30,5 | 169 € | 43,30 € | 24,00 € | 35 € | **+20 €** | **55 €** | **90,97 %**, arrondi 1 € | 50,0 % | 65 € |
| toile-cadre-40x30 | 3:4 30,5 × 40,6, 4:3 40,6 × 30,5 | 199 € | 53,35 € | 24,00 € | 35 € | **+24 €** | **59 €** | **104,86 %**, arrondi 1 € | 50,1 % | 69 € |
| toile-cadre-45x30 | 2:3 30,5 × 45,7, 3:2 45,7 × 30,5 | 209 € | 55,67 € | 24,00 € | 35 € | **+21 €** | **56 €** | **94,44 %**, arrondi 1 € | 50,0 % | 86 € |
| toile-cadre-50x25 | 2:1 50,8 × 25,4 | 199 € | 54,12 € | 24,00 € | 35 € | **+26 €** | **61 €** | **111,80 %**, arrondi 1 € | 50,0 % | 81 € |
| toile-cadre-60x40 | 2:3 40,6 × 61, 3:2 61 × 40,6 | 279 € | 65,72 € | 33,50 € | 49 € | **+2 €** | **51 €** | **26,86 %**, arrondi 1 € | 50,0 % | 91 € |
| toile-cadre-65x50 | 4:5 50,8 × 63,5, 5:4 63,5 × 50,8 | 329 € | 80,41 € | 33,50 € | 49 € | **+1 €** | **50 €** | **24,37 %**, arrondi 1 € | 50,1 % | 90 € |
| toile-cadre-90x70 | 3:4 68,6 × 91,4, 4:3 91,4 × 68,6 | 589 € | 143,80 € | 71,00 € | 103 € | **+21 €** | **124 €** | **45,53 %**, arrondi 1 € | 50,0 % | 144 € |

Sans supplément (règle actuelle gardée) : papier-cadre-50x40 (54,7 % au port actuel), papier-cadre-50x50 (52,6 % au port actuel), papier-cadre-61x45.7 (52,9 % au port actuel), papier-cadre-70x70 (54,3 % au port actuel), papier-cadre-91.4x61 (53,9 % au port actuel), toile-100x75 (53,7 % au port actuel), toile-100x80 (54,5 % au port actuel), toile-50x50 (55,7 % au port actuel), toile-60x40 (50,7 % au port actuel), toile-65x50 (54,1 % au port actuel), toile-70x55 (55,4 % au port actuel), toile-75x50 (56,0 % au port actuel), toile-85x55 (52,1 % au port actuel), toile-90x60 (53,2 % au port actuel), toile-90x70 (53,3 % au port actuel), toile-cadre-100x80 (50,9 % au port actuel), toile-cadre-105x70 (51,1 % au port actuel), toile-cadre-50x40 (51,4 % au port actuel), toile-cadre-50x50 (55,2 % au port actuel), toile-cadre-70x55 (51,3 % au port actuel), toile-cadre-75x50 (51,7 % au port actuel), toile-cadre-85x55 (50,5 % au port actuel), toile-cadre-90x60 (50,9 % au port actuel).

Restent désactivées (port nécessaire > 150 €) : toile-120x120 (188 €), toile-120x60 (214 €), toile-120x80 (188 €), toile-125x100 (188 €), toile-125x65 (205 €), toile-135x135 (188 €), toile-140x105 (188 €), toile-150x100 (188 €), toile-150x120 (188 €), toile-150x75 (232 €), toile-165x120 (188 €), toile-cadre-120x120 (226 €), toile-cadre-120x60 (258 €), toile-cadre-120x80 (242 €), toile-cadre-125x100 (239 €), toile-cadre-125x65 (283 €), toile-cadre-135x135 (188 €), toile-cadre-140x105 (228 €), toile-cadre-150x100 (217 €), toile-cadre-150x120 (188 €), toile-cadre-150x75 (241 €), toile-cadre-165x120 (200 €).

Parmi elles, 10 passent déjà 50 % **au port actuel** (188 €, sans supplément) grâce à l'échelle : toile-120x120, toile-120x80, toile-125x100, toile-135x135, toile-140x105, toile-150x100, toile-150x120, toile-165x120, toile-cadre-135x135, toile-cadre-150x120. Elles restent fermées (port > 150 €) ; Min's peut les rouvrir telles quelles s'il accepte ce port.

### Australie (AU)

- 57 lignes qui étaient sous 50 % au prix plancher : **26 à relever** (port ≤ 150 €), **15 sans supplément** désormais (l'échelle suffit), **16 au-delà de 150 €** (port nécessaire, supplément compris ; restent désactivées).

| Ligne (admin) | Formats | Prix œuvre (échelle) | Fabrication | Port coût HT | Port actuel | **Supplément** | **Nouveau port TTC** | **Règle : coût + marge %** | Marge après | Port proposé avant (plancher) |
|---|---|---|---|---|---|---|---|---|---|---|
| papier-cadre-40x30 | 3:4 30 × 40, 4:3 40 × 30 | 169 € | 24,00 € | 69,03 € | 100 € | **+41 €** | **141 €** | **70,21 %**, arrondi 1 € | 50,1 % | 171 € |
| papier-cadre-50x40 | 4:5 40 × 50, 5:4 50 × 40 | 229 € | 41,60 € | 69,03 € | 100 € | **+39 €** | **139 €** | **67,80 %**, arrondi 1 € | 50,1 % | 189 € |
| papier-cadre-50x50 | 1:1 50 × 50 | 259 € | 43,20 € | 69,03 € | 100 € | **+14 €** | **114 €** | **37,62 %**, arrondi 1 € | 50,0 % | 184 € |
| toile-135x135 | 1:1 134,6 × 134,6 | 729 € | 187,85 € | 74,02 € | 107 € | **+33 €** | **140 €** | **57,61 %**, arrondi 1 € | 50,0 % | 340 € |
| toile-20x20 | 1:1 20,3 × 20,3 | 79 € | 20,95 € | 6,38 € | 10 € | **+3 €** | **13 €** | **69,80 %**, arrondi 1 € | 50,3 % | 13 € |
| toile-25x20 | 4:5 20,3 × 25,4, 5:4 25,4 × 20,3 | 79 € | 21,86 € | 6,38 € | 10 € | **+6 €** | **16 €** | **108,98 %**, arrondi 1 € | 50,3 % | 16 € |
| toile-30x20 | 2:3 20,3 × 30,5, 3:2 30,5 × 20,3 | 89 € | 32,81 € | 6,38 € | 10 € | **+32 €** | **42 €** | **448,58 %**, arrondi 1 € | 50,1 % | 52 € |
| toile-45x30 | 2:3 30,5 × 45,7, 3:2 45,7 × 30,5 | 149 € | 42,85 € | 7,76 € | 12 € | **+8 €** | **20 €** | **114,77 %**, arrondi 1 € | 50,1 % | 60 € |
| toile-cadre-100x50 | 2:1 101,6 × 50,8 | 529 € | 153,77 € | 26,90 € | 39 € | **+32 €** | **71 €** | **119,95 %**, arrondi 1 € | 50,0 % | 81 € |
| toile-cadre-100x75 | 3:4 76,2 × 101,6, 4:3 101,6 × 76,2 | 659 € | 185,76 € | 26,90 € | 39 € | **+8 €** | **47 €** | **45,60 %**, arrondi 1 € | 50,0 % | 97 € |
| toile-cadre-100x80 | 4:5 81,3 × 101,6, 5:4 101,6 × 81,3 | 649 € | 192,02 € | 26,90 € | 39 € | **+39 €** | **78 €** | **141,63 %**, arrondi 1 € | 50,0 % | 138 € |
| toile-cadre-105x70 | 2:3 71,1 × 106,7, 3:2 106,7 × 71,1 | 639 € | 185,76 € | 26,90 € | 39 € | **+28 €** | **67 €** | **107,55 %**, arrondi 1 € | 50,0 % | 97 € |
| toile-cadre-120x80 | 2:3 81,3 × 121,9, 3:2 121,9 × 81,3 | 699 € | 220,07 € | 33,02 € | 48 € | **+93 €** | **141 €** | **255,84 %**, arrondi 1 € | 50,0 % | 211 € |
| toile-cadre-20x20 | 1:1 20,3 × 20,3 | 129 € | 42,90 € | 6,38 € | 10 € | **+26 €** | **36 €** | **370,21 %**, arrondi 1 € | 50,2 % | 36 € |
| toile-cadre-25x20 | 4:5 20,3 × 25,4, 5:4 25,4 × 20,3 | 139 € | 46,79 € | 6,38 € | 10 € | **+28 €** | **38 €** | **396,34 %**, arrondi 1 € | 50,0 % | 38 € |
| toile-cadre-30x20 | 2:3 20,3 × 30,5, 3:2 30,5 × 20,3 | 139 € | 74,09 € | 6,38 € | 10 € | **+119 €** | **129 €** | **1584,95 %**, arrondi 1 € | 50,1 % | 129 € |
| toile-cadre-30x30 | 1:1 30,5 × 30,5 | 169 € | 60,02 € | 7,76 € | 12 € | **+45 €** | **57 €** | **512,11 %**, arrondi 1 € | 50,1 % | 67 € |
| toile-cadre-40x30 | 3:4 30,5 × 40,6, 4:3 40,6 × 30,5 | 199 € | 69,31 € | 7,76 € | 12 € | **+46 €** | **58 €** | **522,85 %**, arrondi 1 € | 50,1 % | 68 € |
| toile-cadre-45x30 | 2:3 30,5 × 45,7, 3:2 45,7 × 30,5 | 209 € | 97,49 € | 7,76 € | 12 € | **+129 €** | **141 €** | **1414,17 %**, arrondi 1 € | 50,0 % | 171 € |
| toile-cadre-50x25 | 2:1 50,8 × 25,4 | 199 € | 74,09 € | 8,33 € | 12 € | **+63 €** | **75 €** | **650,30 %**, arrondi 1 € | 50,0 % | 95 € |
| toile-cadre-50x40 | 3:4 38,1 × 50,8, 4:3 50,8 × 38,1 | 259 € | 87,32 € | 9,72 € | 14 € | **+50 €** | **64 €** | **448,69 %**, arrondi 1 € | 50,1 % | 84 € |
| toile-cadre-50x50 | 1:1 50,8 × 50,8 | 309 € | 97,49 € | 11,10 € | 16 € | **+36 €** | **52 €** | **290,39 %**, arrondi 1 € | 50,0 % | 112 € |
| toile-cadre-65x50 | 4:5 50,8 × 63,5, 5:4 63,5 × 50,8 | 329 € | 113,83 € | 11,10 € | 16 € | **+70 €** | **86 €** | **545,64 %**, arrondi 1 € | 50,0 % | 126 € |
| toile-cadre-70x55 | 3:4 53,3 × 71,1, 4:3 71,1 × 53,3 | 359 € | 124,94 € | 11,10 € | 16 € | **+77 €** | **93 €** | **598,19 %**, arrondi 1 € | 50,0 % | 113 € |
| toile-cadre-75x50 | 2:3 50,8 × 76,2, 3:2 76,2 × 50,8 | 359 € | 141,76 € | 11,10 € | 16 € | **+133 €** | **149 €** | **1018,61 %**, arrondi 1 € | 50,0 % | 199 € |
| toile-cadre-85x55 | 2:3 55,9 × 83,8, 3:2 83,8 × 55,9 | 489 € | 141,76 € | 11,10 € | 16 € | **+3 €** | **19 €** | **42,64 %**, arrondi 1 € | 50,0 % | 59 € |

Sans supplément (règle actuelle gardée) : papier-cadre-70x70 (53,5 % au port actuel), toile-120x120 (53,5 % au port actuel), toile-125x100 (55,8 % au port actuel), toile-140x105 (52,3 % au port actuel), toile-150x100 (52,8 % au port actuel), toile-150x120 (50,2 % au port actuel), toile-150x75 (53,4 % au port actuel), toile-30x30 (54,6 % au port actuel), toile-40x30 (55,9 % au port actuel), toile-50x25 (53,8 % au port actuel), toile-50x50 (57,8 % au port actuel), toile-60x40 (50,9 % au port actuel), toile-75x50 (54,2 % au port actuel), toile-cadre-80x80 (51,2 % au port actuel), toile-cadre-90x60 (51,6 % au port actuel).

Restent désactivées (port nécessaire > 150 €) : papier-cadre-100x100 (502 €), papier-cadre-30.5x20.3 (210 €), papier-cadre-40.6x30.5 (199 €), papier-cadre-61x45.7 (200 €), papier-cadre-91.4x61 (260 €), toile-cadre-100x100 (175 €), toile-cadre-120x120 (404 €), toile-cadre-120x60 (179 €), toile-cadre-125x100 (231 €), toile-cadre-125x65 (159 €), toile-cadre-135x135 (561 €), toile-cadre-140x105 (338 €), toile-cadre-150x100 (345 €), toile-cadre-150x120 (511 €), toile-cadre-150x75 (285 €), toile-cadre-60x40 (169 €).

**À trancher par Min's** : 10 lignes de la liste « au-delà de 150 € » de `ports-hors-ue.md` repassent sous 150 € avec l'échelle et sont donc **dans le tableau ci-dessus** (rouvrables avec leur supplément) : papier-cadre-40x30 (141 €), papier-cadre-50x40 (139 €), papier-cadre-50x50 (114 €), toile-140x105 (66 €), toile-150x100 (66 €), toile-150x120 (85 €), toile-135x135 (140 €), toile-cadre-45x30 (141 €), toile-cadre-75x50 (149 €), toile-cadre-120x80 (141 €). Si Min's préfère les garder fermées, il suffit de ne pas les cocher « Actif ».

Total : **58 lignes restent désactivées** (contre 68 au prix plancher).

## Ordre d'application proposé

1. Oui de Min's sur cette échelle.
2. Minamba : plancher serveur à 50 % (arrondi au 9 supérieur), puis la grille par format (migration additive, R060) ; Omar contrôle ; Adam teste offre, panier et Stripe sur 3 œuvres (une carrée, une 3:4, une panoramique).
3. En attendant la grille : prix de départ des 52 œuvres (8 valeurs ci-dessus, script `prix_depart.py` à écrire) ; le site tient alors R064 partout avec la colonne entre parenthèses.
4. Ports hors UE : saisie ligne par ligne (admin Livraison ou `PUT admin/shipping/{pays}/{taille}`, `ruleKind` marge-pourcent, `roundCents` 100), relecture après chaque écriture ; jamais le bouton « Appliquer à toutes les lignes hors UE ». **Seulement une fois les nouveaux prix en ligne** : avec les prix actuels, ces suppléments ne suffisent pas.
5. Relecture par script des 52 offres publiques contre cette échelle, puis fiches produit réalignées (formats et prix depuis l'offre publique datée).

## R065 grands formats

Souleymane, 24/12/2026. **Proposition, rien n'est changé sur le site ni en base.** Décision de Min's (Telegram 24/12 05:02, R065) : Printumo seul, toiles 70 × 70 et plus à 35-40 % de marge, petits et moyens formats à 50 % au moins (R064). Cette section **remplace, pour ces lignes,** les prix de l'échelle ci-dessus ; les autres lignes ne changent pas.

- Périmètre : toiles (nue et cadre flottant) d'au moins 4 600 cm², c'est-à-dire tous les formats que Printumo fabrique comme grands (55,9 × 83,8 et 61 × 76,2 compris, un peu sous 4 900 cm² mais au coût grand format ; sinon ils restaient plus chers que le 70 × 70).
- Méthode : inchangée (marge = prix - 12,3 % - 1,5 % - 0,25 € - coût payé), prix fini en 9, France et UE.
- Colonne « Sans baisse » : le plus haut entre le nouveau prix et le prix **en ligne aujourd'hui** ; « = » quand c'est le nouveau prix.

### Toile sans cadre

| Proportion | Format (cm) | Surface | En ligne | Échelle R064 | **Prix R065** | Marge R065 | Sans baisse (marge) |
|---|---|---|---|---|---|---|---|
| 1:1 | 71,1 × 71,1 | 5055 cm² | 209 € | 449 € | **329 €** | 37,3 % | = |
| 1:1 | 81,3 × 81,3 | 6610 cm² | 219 € | 499 € | **339 €** | 38,2 % | = |
| 1:1 | 101,6 × 101,6 | 10323 cm² | 279 € | 559 € | **349 €** | 39,0 % | = |
| 1:1 | 121,9 × 121,9 | 14860 cm² | 349 € | 649 € | **389 €** | 39,0 % | = |
| 1:1 | 134,6 × 134,6 | 18117 cm² | 409 € | 729 € | **399 €** | 39,0 % | 409 € (40,1 %) |
| 2:1 | 101,6 × 50,8 | 5161 cm² | 249 € | 449 € | **309 €** | 39,5 % | = |
| 2:1 | 121,9 × 61 | 7436 cm² | 309 € | 509 € | **329 €** | 39,2 % | = |
| 2:1 | 127 × 63,5 | 8064 cm² | 339 € | 529 € | **339 €** | 39,5 % | = |
| 2:1 | 152,4 × 76,2 | 11613 cm² | 409 € | 589 € | **369 €** | 35,7 % | 409 € (40,7 %) |
| 2:3 | 55,9 × 83,8 / 83,8 × 55,9 | 4684 cm² | 229 € | 439 € | **289 €** | 38,7 % | = |
| 2:3 | 61 × 91,4 / 91,4 × 61 | 5575 cm² | 249 € | 479 € | **309 €** | 39,7 % | = |
| 2:3 | 71,1 × 106,7 / 106,7 × 71,1 | 7586 cm² | 309 € | 519 € | **339 €** | 39,1 % | = |
| 2:3 | 81,3 × 121,9 / 121,9 × 81,3 | 9910 cm² | 359 € | 569 € | **349 €** | 39,0 % | 359 € (40,3 %) |
| 2:3 | 101,6 × 152,4 / 152,4 × 101,6 | 15484 cm² | 469 € | 669 € | **389 €** | 39,5 % | 469 € (47,5 %) |
| 3:4 | 61 × 81,3 / 81,3 × 61 | 4959 cm² | 249 € | 449 € | **309 €** | 37,7 % | = |
| 3:4 | 68,6 × 91,4 / 91,4 × 68,6 | 6270 cm² | 289 € | 489 € | **319 €** | 37,9 % | = |
| 3:4 | 76,2 × 101,6 / 101,6 × 76,2 | 7742 cm² | 329 € | 529 € | **329 €** | 38,8 % | = |
| 3:4 | 106,7 × 142,2 / 142,2 × 106,7 | 15173 cm² | 489 € | 659 € | **389 €** | 39,2 % | 489 € (48,8 %) |
| 3:4 | 121,9 × 162,6 / 162,6 × 121,9 | 19821 cm² | 579 € | 769 € | **429 €** | 39,4 % | 579 € (51,5 %) |
| 4:5 | 61 × 76,2 / 76,2 × 61 | 4648 cm² | 229 € | 439 € | **299 €** | 38,6 % | = |
| 4:5 | 81,3 × 101,6 / 101,6 × 81,3 | 8260 cm² | 319 € | 529 € | **319 €** | 38,8 % | = |
| 4:5 | 101,6 × 127 / 127 × 101,6 | 12903 cm² | 419 € | 609 € | **369 €** | 39,4 % | 419 € (45,0 %) |
| 4:5 | 121,9 × 152,4 / 152,4 × 121,9 | 18578 cm² | 519 € | 739 € | **409 €** | 39,9 % | 519 € (49,7 %) |

### Toile cadre flottant

| Proportion | Format (cm) | Surface | En ligne | Échelle R064 | **Prix R065** | Marge R065 | Sans baisse (marge) |
|---|---|---|---|---|---|---|---|
| 1:1 | 71,1 × 71,1 | 5055 cm² | 289 € | 569 € | **399 €** | 35,3 % | = |
| 1:1 | 81,3 × 81,3 | 6610 cm² | 319 € | 619 € | **419 €** | 37,3 % | = |
| 1:1 | 101,6 × 101,6 | 10323 cm² | 399 € | 709 € | **449 €** | 39,4 % | = |
| 1:1 | 121,9 × 121,9 | 14860 cm² | 499 € | 769 € | **519 €** | 39,3 % | = |
| 1:1 | 134,6 × 134,6 | 18117 cm² | 579 € | 869 € | **549 €** | 39,6 % | 579 € (42,0 %) |
| 2:1 | 101,6 × 50,8 | 5161 cm² | 349 € | 529 € | **399 €** | 40,0 % | = |
| 2:1 | 121,9 × 61 | 7436 cm² | 429 € | 609 € | **429 €** | 39,3 % | = |
| 2:1 | 127 × 63,5 | 8064 cm² | 539 € | 699 € | **469 €** | 35,3 % | 539 € (41,9 %) |
| 2:1 | 152,4 × 76,2 | 11613 cm² | 559 € | 759 € | **479 €** | 35,0 % | 559 € (42,4 %) |
| 2:3 | 55,9 × 83,8 / 83,8 × 55,9 | 4684 cm² | 289 € | 489 € | **379 €** | 43,5 % | = |
| 2:3 | 61 × 91,4 / 91,4 × 61 | 5575 cm² | 349 € | 559 € | **389 €** | 39,4 % | = |
| 2:3 | 71,1 × 106,7 / 106,7 × 71,1 | 7586 cm² | 449 € | 639 € | **439 €** | 36,5 % | 449 € (37,6 %) |
| 2:3 | 81,3 × 121,9 / 121,9 × 81,3 | 9910 cm² | 509 € | 699 € | **459 €** | 37,1 % | 509 € (42,0 %) |
| 2:3 | 101,6 × 152,4 / 152,4 × 101,6 | 15484 cm² | 659 € | 829 € | **539 €** | 38,0 % | 659 € (46,8 %) |
| 3:4 | 61 × 81,3 / 81,3 × 61 | 4959 cm² | 359 € | 539 € | **399 €** | 37,6 % | = |
| 3:4 | 68,6 × 91,4 / 91,4 × 68,6 | 6270 cm² | 409 € | 589 € | **419 €** | 37,8 % | = |
| 3:4 | 76,2 × 101,6 / 101,6 × 76,2 | 7742 cm² | 479 € | 659 € | **439 €** | 36,6 % | 479 € (40,7 %) |
| 3:4 | 106,7 × 142,2 / 142,2 × 106,7 | 15173 cm² | 689 € | 829 € | **529 €** | 36,4 % | 689 € (48,0 %) |
| 3:4 | 121,9 × 162,6 / 162,6 × 121,9 | 19821 cm² | 829 € | 969 € | **629 €** | 38,6 % | 829 € (50,1 %) |
| 4:5 | 61 × 76,2 / 76,2 × 61 | 4648 cm² | 339 € | 529 € | **379 €** | 37,0 % | = |
| 4:5 | 81,3 × 101,6 / 101,6 × 81,3 | 8260 cm² | 469 € | 649 € | **439 €** | 38,2 % | 469 € (41,3 %) |
| 4:5 | 101,6 × 127 / 127 × 101,6 | 12903 cm² | 609 € | 769 € | **499 €** | 36,4 % | 609 € (45,4 %) |
| 4:5 | 121,9 × 152,4 / 152,4 × 121,9 | 18578 cm² | 739 € | 919 € | **579 €** | 38,5 % | 739 € (48,8 %) |

### Papier encadré (hors R065, qui vise les toiles)

| Format (cm) | Prix gardé | Marge |
|---|---|---|
| 1:1 70 × 70 | 389 € | 58,2 % |
| 1:1 100 × 100 | 679 € | 50,4 % |
| 2:3 61 × 91,4 / 91,4 × 61 | 419 € | 57,5 % |

Option si Min's veut aussi le papier : seul le 100 × 100 s'y prête, 679 € → 509 € (38,4 %). Les deux autres passeraient sous le prix en ligne ou sous le 50 × 50.

### Contrôles (script)

- 46 lignes de toile, marges de 35,0 à 43,5 %. Une seule dépasse 40 % : cadre flottant 2:3 55,9 × 83,8 à 379 € (43,5 %), pour rester au-dessus du 50,8 × 76,2 encadré (359 €).
- Dans chaque proportion et finition, les prix montent strictement avec la taille, du plus petit au plus grand.
- Plus petit grand format au-dessus du plus grand moyen format : toile nue 289 € > 269 € ; cadre flottant 379 € > 359 €.
- Toile encadrée toujours plus chère que la toile nue de même taille (40 € au moins).
- Entre proportions différentes, 11 écarts inversés de 10 à 20 € (environ 6 % au plus) : un format un peu plus grand peut coûter moins cher, parce que Printumo facture plus le carré. Invisible sur une œuvre donnée (une seule proportion).
- **À trancher** : 20 lignes sur 46 passent **sous le prix en ligne** (les plus grandes tailles sont déjà à 40-52 % de marge). Exemple : 3:4 cadre flottant 121,9 × 162,6, 829 € → 629 €. La colonne « Sans baisse » garde ces prix, mais sort alors de la fourchette 35-40 %.
- Plancher serveur : le plancher à 50 % prévu plus haut doit être **par format** (35 % pour ces toiles, 50 % ailleurs), sinon le site refusera ces prix (Minamba). Ces prix demandent la grille par format.

### Marché (relevé d'Ismail, releve-marche.md)

| Taille | Échelle R064 | R065 | Ailleurs (décor non signé) |
|---|---|---|---|
| 70 × 70 toile nue | 449 € | 329 € | dans la fourchette 199-389 € |
| 70 × 70 cadre flottant | 569 € | 399 € | Artdeqo 199 € : toujours le double |
| 100 × 100 toile nue | 559 € | 349 € | labos 159-272 € : au-dessus |
| 100 × 100 cadre flottant | 709 € | 449 € | Artdeqo 299 € : au-dessus (+50 %) |
| 100 × 50 cadre flottant | 529 € | 399 € | Artdeqo 210 € : au-dessus |
| 71 × 107 cadre flottant | 639 € | 439 € | The Poster Club 70 × 100 349 € : +26 % |

Les grandes toiles ne sont plus « hors marché » mais restent dans le haut : cohérent avec un positionnement premium.

### Hors UE (US, CA, AU) aux prix R065

Lignes grand format des tables de `ports-hors-ue.md` recalculées : 77. Des prix plus bas demandent plus de port. Ci-dessous celles qui restent ouvrables (port ≤ 150 €) ; les autres restent désactivées. **Remplace les lignes grand format de la section « Hors UE » ci-dessus.** À trancher : hors UE, viser 35 % (comme R065) ou 50 %.

| Pays | Ligne (admin) | Prix œuvre | Port actuel | Marge au port actuel | Port pour 35 % | Port pour 50 % |
|---|---|---|---|---|---|---|
| CA | toile-100x75 | 329 € | 103 € | 38,7 % | 103 € | 238 € (fermée) |
| CA | toile-100x80 | 319 € | 103 € | 38,7 % | 103 € | 235 € (fermée) |
| CA | toile-85x55 | 289 € | 103 € | 39,1 % | 103 € | 222 € (fermée) |
| CA | toile-90x60 | 309 € | 103 € | 39,6 % | 103 € | 222 € (fermée) |
| CA | toile-90x70 | 319 € | 103 € | 40,0 % | 103 € | 220 € (fermée) |
| CA | toile-cadre-100x80 | 439 € | 103 € | 37,2 % | 103 € | 295 € (fermée) |
| CA | toile-cadre-105x70 | 439 € | 103 € | 38,1 % | 103 € | 282 € (fermée) |
| CA | toile-cadre-85x55 | 379 € | 103 € | 42,3 % | 103 € | 206 € (fermée) |
| CA | toile-cadre-90x60 | 389 € | 103 € | 38,7 % | 103 € | 258 € (fermée) |
| CA | toile-cadre-90x70 | 419 € | 103 € | 36,8 % | 103 € | 294 € (fermée) |
| AU | toile-125x100 | 369 € | 48 € | 38,3 % | 48 € | 183 € (fermée) |
| AU | toile-140x105 | 389 € | 66 € | 32,2 % | 92 € | 291 € (fermée) |
| AU | toile-150x100 | 389 € | 66 € | 32,2 % | 92 € | 291 € (fermée) |
| AU | toile-150x75 | 369 € | 66 € | 36,9 % | 66 € | 224 € (fermée) |
| AU | toile-120x120 | 389 € | 67 € | 34,8 % | 69 € | 259 € (fermée) |
| AU | toile-cadre-85x55 | 379 € | 16 € | 39,7 % | 16 € | 129 € |
| AU | toile-cadre-90x60 | 389 € | 18 € | 37,1 % | 18 € | 163 € (fermée) |
| AU | toile-cadre-80x80 | 419 € | 36 € | 35,8 % | 36 € | 215 € (fermée) |
| AU | toile-cadre-100x50 | 399 € | 39 € | 36,6 % | 39 € | 201 € (fermée) |
| AU | toile-cadre-100x75 | 439 € | 39 € | 32,8 % | 60 € | 267 € (fermée) |
| AU | toile-cadre-100x80 | 439 € | 39 € | 31,2 % | 75 € | 288 € (fermée) |
| AU | toile-cadre-105x70 | 439 € | 39 € | 32,8 % | 60 € | 267 € (fermée) |
| AU | toile-cadre-120x80 | 459 € | 48 € | 26,2 % | 135 € | 381 € (fermée) |
| AU | toile-cadre-120x60 | 429 € | 66 € | 28,6 % | 129 € | 359 € (fermée) |
