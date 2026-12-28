# LSLib subset

This folder contains the parts of Norbyte's LSLib that the editor uses to read
Baldur's Gate 3 package files, LSF resources, and localization files from the
player's own game install.

LSLib is MIT licensed. See LICENSE in this folder.

The native LSLib library is not included. Solid archives are decoded with the
managed LZ4 frame reader already used by this project. Files are taken out of a
package one at a time, except that a solid package has to be unpacked as one
frame before those files can be read.
