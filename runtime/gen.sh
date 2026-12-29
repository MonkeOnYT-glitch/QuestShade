{ echo '.text'
i=0; while read -r n; do printf '.globl %s\n.type %s,%%function\n.p2align 2\n%s:\nbti c\nadrp x16,qs_table+%d\nldr x16,[x16,:lo12:qs_table+%d]\nbr x16\n.size %s,.-%s\n' $n $n $n $((i*8)) $((i*8)) $n $n; i=$((i+1)); done < exports.txt
echo '.section .note.GNU-stack,"",%progbits'; } > stubs.S
{ echo "#define QS_N $(wc -l < exports.txt)"; echo 'static const char* const names[QS_N]={'; sed 's/.*/"&",/' exports.txt; echo '};'; } > names.h
